using Dilo.Core.Text;

namespace Dilo.Core.Ai;

/// <summary>What became of one dictation: the text to type, and what changed on the way.</summary>
public sealed record Polished(string Text, string Heard, string? FixedBy, IReadOnlyList<Fix> WordFixes, string? AiProblem, TimeSpan AiTook)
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
        Func<FixRequest, FixRequest>? addContext = null, CancellationToken ct = default)
    {
        var (text, fixes) = SoundAlike.Apply(heard, words);
        string? fixedBy = fixes.Count > 0 ? "Your words" : null;
        string? problem = null;
        var took = TimeSpan.Zero;

        if (ai is not null && text.Trim().Length > 0)
        {
            var request = new FixRequest(text, words, SaidBefore: Recent);
            if (addContext is not null) request = addContext(request);
            var started = DateTime.UtcNow;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(wait);
            try
            {
                var answer = await ai.FixAsync(request, timeout.Token).WaitAsync(timeout.Token);
                var accepted = AiGuard.Accept(text, answer);
                if (accepted is null) problem = answer is null ? ai.Problem ?? $"{ai.Name} didn't answer." : $"{ai.Name} changed too much, so Dilo kept its own version.";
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

        Remember(text);
        return new Polished(text, heard, fixedBy, fixes, problem, took);
    }

    private void Remember(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        _recent.Enqueue(text);
        while (_recent.Count > 3) _recent.Dequeue();
    }
}
