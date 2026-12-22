using Dilo.Core.Text;

namespace Dilo.Core.Ai;

/// <summary>What became of one dictation: the text to type, and what changed on the way.</summary>
public sealed record Polished(string Text, string Heard, string? FixedBy, IReadOnlyList<Fix> WordFixes, string? AiProblem, TimeSpan AiTook,
    string? Command = null)
{
    public bool Changed => Text != Heard;
}

/// <summary>
/// Turns what the voice engine heard into what the person meant, in two steps: first the person's own words
/// (instant, on this PC), then their AI, which Dilo waits for only so long. Whatever the AI answers is
/// checked by <see cref="AiGuard"/>; if it's late, wrong or missing, Dilo's own version is typed.
/// </summary>
public sealed class Polisher
{
    private readonly Queue<string> _recent = new();

    /// <summary>The last few dictations, which the AI gets as context for the next one.</summary>
    public IReadOnlyList<string> Recent => _recent.ToList();

    public async Task<Polished> PolishAsync(string heard, IReadOnlyList<string> words, IAiFixer? ai, TimeSpan wait,
        Func<FixRequest, FixRequest>? addContext = null, CancellationToken ct = default, bool remember = true,
        IReadOnlyList<LearnedFix>? learned = null)
    {
        var (text, fixes) = Local(heard, words, learned);
        string? fixedBy = fixes.Count > 0 ? "Your words" : null;
        string? problem = null;
        var took = TimeSpan.Zero;
        string? command = null;

        if (ai is not null && text.Trim().Length > 0)
        {
            var request = new FixRequest(text, words, SaidBefore: Recent, Learned: learned);
            if (addContext is not null) request = addContext(request);
            var started = DateTime.UtcNow;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(wait);
            try
            {
                var answer = await ai.FixAsync(request, timeout.Token).WaitAsync(timeout.Token);
                // The AI judged the whole dictation an instruction to Dilo, not words to type.
                if (AiGuard.CommandIn(answer, text) is { } instruction) { command = instruction; answer = null; }
                else if (answer?.TrimStart().StartsWith("COMMAND:", StringComparison.OrdinalIgnoreCase) == true) answer = text; // refused: words after all
                var accepted = AiGuard.Accept(text, answer);
                if (command is not null) { }
                else if (accepted is null) problem = answer is null ? ai.Problem ?? $"{ai.Name} didn't answer." : $"{ai.Name} changed too much, so Dilo kept its own version.";
                else if (accepted != text)
                {
                    text = accepted;
                    fixedBy = ai.Name;
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                problem = $"{ai.Name} took longer than {wait.TotalSeconds:0.#} s, so Dilo typed its own version.";
            }
            catch (Exception e) when (e is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
            {
                problem = $"{ai.Name} couldn't start: {e.Message}";
            }
            took = DateTime.UtcNow - started;
        }

        if (remember && command is null) Remember(text);
        return new Polished(text, heard, fixedBy, fixes, problem, took, command);
    }

    /// <summary>The fixes made on this PC: what the person taught Dilo, then their own words.</summary>
    public static (string Text, IReadOnlyList<Fix> Fixes) Local(string heard, IReadOnlyList<string> words, IReadOnlyList<LearnedFix>? learned)
    {
        var (t1, f1) = learned is { Count: > 0 } ? Learning.Apply(heard, learned) : (heard, []);
        var (t2, f2) = SoundAlike.Apply(t1, words, learned?.Where(f => f.Keep).Select(f => f.Heard).ToList());
        return (t2, f1.Concat(f2).ToList());
    }

    /// <summary>Remembers a dictation finished by a <see cref="LiveDraft"/>, as context for the next one.</summary>
    public void Remember(Polished p) => Remember(p.Text);

    internal void Remember(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        _recent.Enqueue(text);
        while (_recent.Count > 3) _recent.Dequeue();
    }
}

/// <summary>
/// Cleans up a dictation while it's still being spoken. Each time a phrase is finished the new words go to the AI
/// (carrying on from what's already fixed), so when the person lets go, only the last phrase is left for it.
/// Long dictations then take about as long to clean up as short ones.
/// </summary>
public sealed class LiveDraft
{
    private readonly Polisher _polisher;
    private readonly IReadOnlyList<string> _words;
    private readonly IAiFixer? _ai;
    private readonly Func<FixRequest, FixRequest>? _context;
    private readonly IReadOnlyList<LearnedFix>? _learned;
    private readonly object _gate = new();
    private string _doneHeard = "";      // the heard words already cleaned up…
    private string _donePolished = "";   // …and what they became
    private string? _fixedBy;
    private readonly List<Fix> _fixes = [];
    private string? _waiting;            // the newest words heard, while the AI is busy with older ones
    private (string Heard, string Instruction)? _command; // the AI judged the whole dictation a command
    private Task _running = Task.CompletedTask;

    public LiveDraft(Polisher polisher, IReadOnlyList<string> words, IAiFixer? ai, Func<FixRequest, FixRequest>? context = null,
        IReadOnlyList<LearnedFix>? learned = null)
    {
        _learned = learned;
        _polisher = polisher;
        _words = words;
        _ai = ai;
        _context = context;
    }

    /// <summary>The cleaned-up words so far changed (raised on a background thread): heard, and what they became.</summary>
    public event Action<string, string>? Revised;

    /// <summary>What's cleaned up so far: the heard words and what they became.</summary>
    public (string Heard, string Polished) SoFar { get { lock (_gate) return (_doneHeard, _donePolished); } }

    /// <summary>The finished phrases so far (as heard). Cheap; call it whenever a phrase ends.</summary>
    public void Update(string heardSoFar)
    {
        if (_ai is null || string.IsNullOrWhiteSpace(heardSoFar)) return;
        lock (_gate)
        {
            _waiting = heardSoFar;
            if (!_running.IsCompleted) return;
            _running = Task.Run(RunAsync);
        }
    }

    private async Task RunAsync()
    {
        while (true)
        {
            string heard;
            lock (_gate)
            {
                if (_waiting is null) return;
                heard = _waiting;
                _waiting = null;
            }
            await StepAsync(heard, TimeSpan.FromSeconds(20), CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Cleans up the words after what's already done; false if the AI gave nothing usable.</summary>
    private async Task<bool> StepAsync(string heard, TimeSpan wait, CancellationToken ct)
    {
        string doneHeard, donePolished;
        lock (_gate) (doneHeard, donePolished) = (_doneHeard, _donePolished);
        var seen = doneHeard; // what this step started from, to tell whether something newer got further meanwhile
        if (!CarriesOn(heard, doneHeard)) (doneHeard, donePolished) = ("", "");
        var rest = heard[doneHeard.Length..].Trim();
        if (rest.Length == 0) return true;
        lock (_gate) if (_command is { } c && c.Heard == heard) return true;

        var carry = donePolished;
        var p = await _polisher.PolishAsync(rest, _words, _ai, wait,
            r => (_context is null ? r : _context(r)) with { ContinuesFrom = carry.Length == 0 ? null : carry },
            ct, remember: false, learned: _learned).ConfigureAwait(false);
        Problem = p.AiProblem;
        if (p.Command is { } command)
        {
            // Only a whole dictation can be a command.
            if (doneHeard.Length == 0) lock (_gate) _command = (heard, command);
            return true;
        }
        if (p.AiProblem is not null) return false; // left for the next try, or for Dilo's own version
        string polished;
        lock (_gate)
        {
            if (_doneHeard != seen) return true; // something newer already got further
            _doneHeard = heard;
            _donePolished = polished = Join(donePolished, p.Text);
            if (p.Changed) _fixedBy = p.FixedBy == "Your words" && _fixedBy is not null ? _fixedBy : p.FixedBy;
            _fixes.AddRange(p.WordFixes);
        }
        try { Revised?.Invoke(heard, polished); } catch (Exception) { }
        return true;
    }

    /// <summary>The last problem the AI had, in plain words.</summary>
    public string? Problem { get; private set; }

    /// <summary>
    /// The whole dictation, cleaned up: waits for the AI (up to <paramref name="wait"/> in all) to finish what it
    /// was doing and the last words. Whatever isn't done in time is Dilo's own version.
    /// </summary>
    public async Task<Polished> FinishAsync(string heard, TimeSpan wait, CancellationToken ct = default)
    {
        var started = DateTime.UtcNow;
        if (_ai is not null)
        {
            lock (_gate) _waiting = null;
            Task running;
            lock (_gate) running = _running;
            try { await running.WaitAsync(wait, ct).ConfigureAwait(false); }
            catch (TimeoutException) { }
            var left = wait - (DateTime.UtcNow - started);
            if (left > TimeSpan.FromMilliseconds(300)) await StepAsync(heard, left, ct).ConfigureAwait(false);
        }

        string doneHeard, donePolished;
        string? fixedBy;
        List<Fix> fixes;
        lock (_gate) (doneHeard, donePolished, fixedBy, fixes) = (_doneHeard, _donePolished, _fixedBy, _fixes.ToList());
        if (!CarriesOn(heard, doneHeard)) (doneHeard, donePolished, fixedBy, fixes) = ("", "", null, []);
        var text = donePolished;
        var rest = heard[doneHeard.Length..].Trim();
        if (rest.Length > 0)
        {
            // Not done by the AI in time: the person's own words, on this PC.
            var (local, localFixes) = Polisher.Local(rest, _words, _learned);
            text = Join(text, local);
            fixes.AddRange(localFixes);
            if (localFixes.Count > 0) fixedBy ??= "Your words";
        }
        (string Heard, string Instruction)? cmd;
        lock (_gate) cmd = _command;
        if (cmd is { } found && found.Heard == heard)
            return new Polished(Polisher.Local(heard, _words, _learned).Text, heard, null, [], null, DateTime.UtcNow - started, found.Instruction);
        var result = new Polished(text, heard, text == heard ? null : fixedBy, fixes, rest.Length > 0 && _ai is not null ? Problem ?? $"{_ai.Name} took too long" : null, DateTime.UtcNow - started);
        _polisher.Remember(result);
        return result;
    }

    /// <summary>Whether the words heard now are the ones already cleaned up plus more words (not a changed ending: "noon" -> "noon?").</summary>
    private static bool CarriesOn(string heard, string done) =>
        heard.StartsWith(done, StringComparison.Ordinal) && (heard.Length == done.Length || done.Length == 0 || char.IsWhiteSpace(heard[done.Length]));

    /// <summary>Puts phrases together; one after a finished sentence starts with a capital.</summary>
    public static string Join(string a, string b)
    {
        if (a.Length == 0) return b;
        if (b.Length == 0) return a;
        a = a.TrimEnd();
        b = b.TrimStart();
        if (a[^1] is '.' or '!' or '?' && char.IsLower(b[0])) b = char.ToUpperInvariant(b[0]) + b[1..];
        return a + " " + b;
    }
}
