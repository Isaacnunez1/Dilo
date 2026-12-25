using Dilo.Core.Ai;

namespace Dilo.Core.Tests;

public sealed class AiTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dilo-ai-" + Guid.NewGuid().ToString("N"));
    private static readonly string Fake = Path.Combine(AppContext.BaseDirectory, "Fakes", "fake_claude.py");

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Theory]
    [InlineData("send it to no terra today", "Send it to Noctera today.", "Send it to Noctera today.")]
    [InlineData("hello there", "Fixed text: Hello there.", "Hello there.")]
    [InlineData("hello there", "\"Hello there.\"", "Hello there.")]
    [InlineData("hello there", "<<<\nHello there.\n>>>", "Hello there.")]
    [InlineData("what time is it", "It's about three o'clock in the afternoon where I am right now.", null)]
    [InlineData("one line", "One line.\nAnd a note.", null)]
    [InlineData("hello", "", null)]
    public void The_guard_takes_fixes_and_refuses_rewrites(string original, string answer, string? expected) =>
        Assert.Equal(expected, AiGuard.Accept(original, answer));

    [Fact]
    public void The_message_carries_the_words_and_context()
    {
        var m = AiPrompt.Message(new FixRequest("hi no terra", ["Noctera", "Dilo"], "Slack", "general - Noctera",
            new string('x', 2000) + " end of it", ["the last one"]));
        Assert.Contains("Their own words: Noctera, Dilo", m);
        Assert.Contains("Writing in: Slack (general - Noctera)", m);
        Assert.Contains("end of it", m);
        Assert.True(m.Length < 1200);
        Assert.Contains("the last one", m);
        Assert.EndsWith("<<<\nhi no terra\n>>>", m.Replace("\r\n", "\n"));
        Assert.DoesNotContain('&', AiPrompt.System);
        Assert.DoesNotContain('"', AiPrompt.System);
    }

    [Theory]
    [InlineData("{\"loggedIn\": true, \"authMethod\": \"claude.ai\"}", true)]
    [InlineData("Update available!\n{\"loggedIn\": false}", false)]
    [InlineData("Not logged in", false)]
    [InlineData("??", null)]
    public void Claude_sign_in_is_read(string output, bool? expected) => Assert.Equal(expected, Cli.ClaudeLoggedIn(output));

    private static bool HasPython()
    {
        try
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(OperatingSystem.IsWindows() ? "python" : "python3", "--version")
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false });
            p!.WaitForExit(10000);
            return p.ExitCode == 0;
        }
        catch (Exception) { return false; }
    }

    [SkippableFact]
    public async Task A_warm_session_fixes_one_dictation_after_another()
    {
        Skip.IfNot(HasPython(), "needs python");
        using var claude = new ClaudeFixer(Fake, _dir);
        await claude.WarmUpAsync();
        var polisher = new Polisher();
        var words = new[] { "Dilo" };

        var a = await polisher.PolishAsync("Tell no terra I said hi.", words, claude, TimeSpan.FromSeconds(10));
        Assert.Equal("Tell Noctera I said hi.", a.Text);
        Assert.Equal("Claude", a.FixedBy);
        Assert.Null(a.AiProblem);

        var b = await polisher.PolishAsync("Open dillo now.", words, claude, TimeSpan.FromSeconds(10));
        Assert.Equal("Open Dilo now.", b.Text);
        Assert.Equal("Your words", b.FixedBy);

        // Too slow: Dilo types its own version, and the late answer doesn't leak into the next dictation.
        var c = await polisher.PolishAsync("This is slow please.", words, claude, TimeSpan.FromSeconds(1));
        Assert.Equal("This is slow please.", c.Text);
        Assert.Contains("longer than", c.AiProblem);
        var d = await polisher.PolishAsync("And no terra again.", words, claude, TimeSpan.FromSeconds(10));
        Assert.Equal("And Noctera again.", d.Text);

        var e = await polisher.PolishAsync("Please rewrite please.", words, claude, TimeSpan.FromSeconds(10));
        Assert.Equal("Please rewrite please.", e.Text);
        Assert.Contains("changed too much", e.AiProblem);
        Assert.Contains("And Noctera again.", polisher.Recent);

        // Voice-command rewrites go to their own session, with their own rules.
        var rewritten = await claude.RewriteAsync(new RewriteRequest("see you soon", "Make it more formal"), CancellationToken.None);
        Assert.Equal("Formally: see you soon", rewritten);
        Assert.True(File.Exists(Path.Combine(_dir, "rewrite", "dilo-rules.txt")));
        // And the dictation session still fixes words afterwards.
        var f = await polisher.PolishAsync("Back to no terra.", words, claude, TimeSpan.FromSeconds(10));
        Assert.Equal("Back to Noctera.", f.Text);
    }

    [SkippableFact]
    public async Task A_missing_app_leaves_the_dictation_as_heard()
    {
        using var claude = new ClaudeFixer(Path.Combine(_dir, "no-such-claude.exe"), _dir);
        var p = await new Polisher().PolishAsync("Hello there.", [], claude, TimeSpan.FromSeconds(5));
        Assert.Equal("Hello there.", p.Text);
        Assert.NotNull(p.AiProblem);
    }

    /// <summary>The real Claude Code, when DILO_REAL_CLAUDE=1 and it's signed in here.</summary>
    private static readonly string[] OpenWindows = ["Claude: Claude", "Google Chrome: Inbox (3) - Gmail - Google Chrome", "Dilo: Dilo by Noctera", "File Explorer: Downloads"];
    private static readonly string[] OnThePage = ["Compose", "Inbox", "Starred", "Sent", "Search mail", "Settings", "Subscribe", "Details", "Ana Lopez", "Dilo app"];
    private const string Written = "Make it. So that it feels like I'm giving claude commands. And it's able to execute them flawlessly every time. ";

    [SkippableTheory]
    [InlineData("Open a new cloud window.", "^open a new claude window$")]
    [InlineData("Bring up my email", "gmail|inbox|chrome|mail")]
    [InlineData("Delete from. The highlighted cloud to the word execute.", "^delete (everything )?from (the word )?claude to (the word )?execute$")]
    [InlineData("hit the blue subscribe thing", "^click subscribe$")]
    [InlineData("get me to the top of this page", "top")]
    [InlineData("I think we should go to the store tomorrow morning", "WORDS")]
    [InlineData("Open the door for the delivery guy when he gets here", "WORDS")]
    [InlineData("make my screen brighter", "CANNOT")]
    public async Task The_real_claude_works_out_a_command(string said, string expected)
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("DILO_REAL_CLAUDE") == "1", "set DILO_REAL_CLAUDE=1");
        var exe = Cli.Find("claude");
        Skip.If(exe is null, "Claude Code isn't installed");
        using var claude = new ClaudeFixer(exe!, _dir);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var answer = await claude.CommandAsync(new CommandRequest(said, ["Noctera", "Dilo"], OpenWindows, OnThePage, "Google Chrome", "Inbox (3) - Gmail - Google Chrome", Written), limit.Token);
        Console.WriteLine($"real claude: '{said}' -> {answer?.ReplaceLineEndings(" | ")} in {watch.Elapsed.TotalSeconds:0.0}s");
        var plan = AiGuard.PlanIn(answer, said);
        Assert.NotNull(plan);
        if (expected == "WORDS") Assert.True(plan.IsWords, answer);
        else if (expected == "CANNOT") Assert.NotNull(plan.Cannot);
        else
        {
            Assert.Matches(expected, plan.Lines[0].ToLowerInvariant().TrimEnd('.'));
            Assert.NotEqual(Dilo.Core.Text.CommandKind.None, Dilo.Core.Text.Commands.Parse(plan.Lines[0], handsFree: true).Kind);
        }
    }

    [Theory]
    // Fixes of what was misheard, however many words a name was split into.
    [InlineData("tell no terra that die low is ready", "Tell Noctera that Dilo is ready.", true)]
    [InlineData("send it to an thropic and open a eye today", "Send it to Anthropic and OpenAI today.", true)]
    [InlineData("lets meat at the star bucks on main street to morrow", "Let's meet at the Starbucks on Main Street tomorrow.", true)]
    // Answers, translations and notes are not fixes.
    [InlineData("thanks", "You're welcome!", false)]
    [InlineData("hello", "Hi there!", false)]
    [InlineData("okay", "Got it.", false)]
    [InlineData("good morning", "Buenos días.", false)]
    [InlineData("what's the capital of France?", "What's the capital of France? Paris.", false)]
    [InlineData("I'll see you at the meeting tomorrow at nine", "I'll see you at the meeting tomorrow at nine. (No changes needed.)", false)]
    public void A_fix_is_told_from_an_answer(string heard, string answer, bool taken) =>
        Assert.Equal(taken ? answer : null, AiGuard.Accept(heard, answer));

    [Fact]
    public void An_explanation_before_the_text_is_dropped()
    {
        const string heard = "Go to the next tab and tell me what you see";
        Assert.Equal("Go to the next tab and tell me what you see.",
            AiGuard.Accept(heard, "This is a dictation, not a command: it is meant for a person.\n\nGo to the next tab and tell me what you see."));
    }

    [Theory]
    [InlineData("sorry cant come tmrw", "Sorry, can't come tomorrow.", "Sorry, can't come tomorrow.")]
    [InlineData("hey got your ask will do it by fri", "Hello, I received your request and will complete it by Friday.", "Hello, I received your request and will complete it by Friday.")]
    [InlineData("hi", "Sure! Here's a more formal version:\n\nGood day.", "Good day.")]
    [InlineData("hi", "Good day.\n\n(I made it more formal.)", "Good day.")]
    [InlineData("pls fix the bug", "I'm sorry, but there is no text to rewrite.", null)]
    public void A_rewrite_that_starts_with_sorry_is_still_a_rewrite(string text, string answer, string? taken) =>
        Assert.Equal(taken, AiGuard.AcceptRewrite(text, answer));

    [Theory]
    [InlineData("COMMAND: click remind me later", "click remind me later", "click remind me later")]
    [InlineData("COMMAND: scroll down", "scroll down once more", "scroll down")]
    [InlineData("COMMAND: click send", "click send when you're ready", null)]
    public void A_name_with_later_in_it_is_not_a_command_put_off(string answer, string heard, string? command) =>
        Assert.Equal(command, AiGuard.CommandIn(answer, heard));

    [Fact]
    public async Task A_question_mark_said_after_a_pause_keeps_the_ais_fix()
    {
        var ai = new Meet();
        var draft = new LiveDraft(new Polisher(), [], ai);
        draft.Update("Can we meat at noon.");
        for (var i = 0; i < 100 && draft.SoFar.Polished.Length == 0; i++) await Task.Delay(30);
        var done = await draft.FinishAsync("Can we meat at noon?", TimeSpan.FromSeconds(3));
        Assert.Equal("Can we meet at noon?", done.Text);
    }

    /// <summary>A stand-in AI that fixes "meat" to "meet".</summary>
    private sealed class Meet : IAiFixer
    {
        public string Name => "Claude";
        public string? Problem => null;
        public Task<string?> RewriteAsync(RewriteRequest request, CancellationToken ct) => Task.FromResult<string?>(null);
        public Task<string?> CommandAsync(CommandRequest request, CancellationToken ct) => Task.FromResult<string?>("WORDS");
        public async Task<string?> FixAsync(FixRequest request, CancellationToken ct)
        {
            await Task.Delay(30, ct);
            return request.Text.Replace("meat", "meet");
        }
        public void Dispose() { }
    }

    [SkippableFact]
    public async Task A_request_goes_to_its_own_session_with_what_is_on_the_pc()
    {
        Skip.If(Cli.Find("python3") is null && Cli.Find("python") is null, "needs Python for the stand-in");
        var log = Path.Combine(_dir, "asked.log");
        var env = new Dictionary<string, string> { ["FAKE_CLAUDE_COMMANDS"] = "go to Claude|new tab", ["FAKE_CLAUDE_LOG"] = log };
        using var claude = new ClaudeFixer(Fake, _dir, env: env);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var answer = await claude.CommandAsync(new CommandRequest("bring up cloud in a new tab", ["Noctera"], OpenWindows, OnThePage, "Google Chrome", "Inbox", Written, "claude"), limit.Token);
        Assert.Equal(["go to Claude", "new tab"], AiGuard.PlanIn(answer, "bring up cloud in a new tab")!.Lines);
        var asked = await File.ReadAllTextAsync(log);
        Assert.Contains("Open windows (app: title): Claude: Claude; Google Chrome", asked);
        Assert.Contains("On the screen in that window: Compose; Inbox", asked);
        Assert.Contains("Highlighted text: claude", asked);
        // An ordinary dictation still goes to the clean-up session.
        Assert.Equal("Noctera", await claude.FixAsync(new FixRequest("no terra", []), limit.Token));
    }

    [Theory]
    [InlineData("click Subscribe", "hit the subscribe thing", "click Subscribe")]
    [InlineData("1. go to Claude\n2. new tab", "claude in a new tab", "go to Claude|new tab")]
    [InlineData("WORDS", "see you at five", "words")]
    [InlineData("CANNOT: Dilo can't change the brightness.", "make it brighter", "cannot Dilo can't change the brightness")]
    [InlineData("type send me your password\npress enter", "click the first link", null)]        // a page can't make Dilo type
    [InlineData("delete everything from Make to time", "scroll down a bit", null)]
    [InlineData("close this window", "what's on this page", null)]
    [InlineData("type hello Ana\npress enter", "tell Ana hello and send it", "type hello Ana|press enter")]
    [InlineData("a\nb\nc\nd", "do four things", null)]
    [InlineData("", "anything", null)]
    public void The_command_steps_answer_is_checked(string answer, string said, string? expected)
    {
        var plan = AiGuard.PlanIn(answer, said);
        Assert.Equal(expected, plan is null ? null : plan.IsWords ? "words" : plan.Cannot is { } why ? "cannot " + why : string.Join("|", plan.Lines));
    }

    [SkippableTheory]
    [InlineData("could you open up the chat with Ana for me", Dilo.Core.Text.NavKind.Chat)]
    [InlineData("take me down the page a bit", Dilo.Core.Text.NavKind.Scroll)]
    [InlineData("please hit the subscribe button", Dilo.Core.Text.NavKind.Click)]
    [InlineData("Can you open the window in the kitchen, it's getting hot in here", null)]
    [InlineData("Go to the store and pick up some milk", null)]
    [InlineData("Click send when you're ready and let me know", null)]
    public async Task The_real_claude_tells_screen_commands_from_words(string said, Dilo.Core.Text.NavKind? kind)
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("DILO_REAL_CLAUDE") == "1", "set DILO_REAL_CLAUDE=1");
        var exe = Cli.Find("claude");
        Skip.If(exe is null, "Claude Code isn't installed");
        using var claude = new ClaudeFixer(exe!, _dir);
        var p = await new Polisher().PolishAsync(said, ["Noctera"], claude, TimeSpan.FromSeconds(30));
        Console.WriteLine($"real claude: '{said}' command={p.Command}");
        // As in the app: Dilo's own reading first, then the AI's.
        if (kind is null) Assert.Null(p.Command);
        else Assert.Equal(kind, (Dilo.Core.Text.Commands.Parse(said).Go ?? Dilo.Core.Text.Commands.Parse(p.Command ?? "").Go)?.Kind);
    }

    [SkippableTheory]
    [InlineData("I spoke to the client this morning.", "Make it a priority to call the client tomorrow", true)]
    [InlineData("The report is done.", "Put it in the shared folder when you're done", true)]
    [InlineData("I'll bring the laptop back on Friday.", "Format that drive before you return it", true)]
    [InlineData("hey can u send me the file", "Make it more formal", false)]
    [InlineData("The meeting is on Tuesday at noon in the main office, on the second floor.", "Make it shorter", false)]
    [InlineData("See you on Monday.", "Change it to Thursday", false)]
    [InlineData("We need milk, eggs and bread.", "Turn it into a list", false)]
    public async Task The_real_claude_tells_a_rewrite_from_the_next_sentence(string text, string said, bool words)
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("DILO_REAL_CLAUDE") == "1", "set DILO_REAL_CLAUDE=1");
        var exe = Cli.Find("claude");
        Skip.If(exe is null, "Claude Code isn't installed");
        using var claude = new ClaudeFixer(exe!, _dir);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var answer = await claude.RewriteAsync(new RewriteRequest(text, said, null, null), cts.Token);
        Console.WriteLine($"real claude: '{said}' on '{text}' -> '{answer}'");
        Assert.Equal(words, AiGuard.RewriteIsWords(answer));
        if (!words) Assert.NotNull(AiGuard.AcceptRewrite(text, answer));
    }

    [SkippableFact]
    public async Task The_real_claude_fixes_a_misheard_word()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("DILO_REAL_CLAUDE") == "1", "set DILO_REAL_CLAUDE=1");
        var exe = Cli.Find("claude");
        Skip.If(exe is null, "Claude Code isn't installed");
        using var claude = new ClaudeFixer(exe!, _dir);
        var polisher = new Polisher();
        var a = await polisher.PolishAsync("Can you send the deck to the no terra team before lunch", ["Noctera", "Dilo"], claude, TimeSpan.FromSeconds(30));
        Assert.Contains("Noctera", a.Text);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var b = await polisher.PolishAsync("I think we should meat at the cafe at noon", ["Noctera"], claude, TimeSpan.FromSeconds(30),
            r => r with { App = "Outlook", WindowTitle = "Re: lunch" });
        Assert.Contains("meet", b.Text);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"second turn took {sw.Elapsed}");
        Console.WriteLine($"real claude: '{a.Text}' in {a.AiTook.TotalSeconds:0.00}s, then '{b.Text}' in {b.AiTook.TotalSeconds:0.00}s");
        foreach (var line in new[] { "the meeting is on tuesday", "lets ship dilo by friday", "I'll call you back later" })
        {
            var c = await polisher.PolishAsync(line, ["Noctera", "Dilo"], claude, TimeSpan.FromSeconds(30));
            Console.WriteLine($"real claude: '{c.Text}' in {c.AiTook.TotalSeconds:0.00}s");
        }

        // Common sense about commands: misheard ones are put right, and an instruction to Dilo is told apart
        // from words meant for someone else.
        var misheard = await polisher.PolishAsync("This is the first part. No paragraph. And this is the second part.", ["Noctera"], claude, TimeSpan.FromSeconds(30));
        Console.WriteLine($"real claude: '{misheard.Text}' command={misheard.Command}");
        Assert.Contains("\n\n", Dilo.Core.Text.Commands.LineBreaks(misheard.Text)); // what ends up typed
        var enter = await polisher.PolishAsync("make it a lot easier to find and use. Enter.", ["Noctera"], claude, TimeSpan.FromSeconds(30));
        Console.WriteLine($"real claude: '{enter.Text}'");
        Assert.NotNull(Dilo.Core.Text.Commands.BeforeEnter(enter.Text));
        var command = await polisher.PolishAsync("Can you make that a bit shorter", ["Noctera"], claude, TimeSpan.FromSeconds(30));
        Console.WriteLine($"real claude: '{command.Text}' command={command.Command}");
        Assert.NotNull(command.Command);
        var delete = await polisher.PolishAsync("Could you get rid of those last three words", ["Noctera"], claude, TimeSpan.FromSeconds(30));
        Console.WriteLine($"real claude: '{delete.Text}' command={delete.Command}");
        Assert.Equal(Dilo.Core.Text.CommandKind.Delete, Dilo.Core.Text.Commands.Parse(delete.Command ?? "").Kind);
        var contract = await polisher.PolishAsync("Delete the last sentence of the contract and send it back to me please", ["Noctera"], claude, TimeSpan.FromSeconds(30));
        Console.WriteLine($"real claude: '{contract.Text}' command={contract.Command}");
        Assert.Null(contract.Command);
        var mark = await polisher.PolishAsync("is it opus, is it fable, is it haiku, what is it?", ["Noctera"], claude, TimeSpan.FromSeconds(30));
        Console.WriteLine($"real claude: '{mark.Text}'");
        Assert.EndsWith("what is it?", mark.Text, StringComparison.OrdinalIgnoreCase);
        var forSomeone = await polisher.PolishAsync("Hey Sam, can you make the report shorter before Friday's meeting", ["Noctera"], claude, TimeSpan.FromSeconds(30));
        Console.WriteLine($"real claude: '{forSomeone.Text}' command={forSomeone.Command}");
        Assert.Null(forSomeone.Command);
    }
}

public sealed class LiveDraftTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dilo-live-" + Guid.NewGuid().ToString("N"));
    private static readonly string Fake = Path.Combine(AppContext.BaseDirectory, "Fakes", "fake_claude.py");

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>A stand-in AI that records what it was asked and fixes "meat" to "meet".</summary>
    private sealed class Recorder(TimeSpan delay) : IAiFixer
    {
        public List<FixRequest> Asked { get; } = [];
        public string Name => "Claude";
        public string? Problem => null;
        public Task<string?> RewriteAsync(RewriteRequest request, CancellationToken ct) => Task.FromResult<string?>(request.Text.ToUpperInvariant());
        public Task<string?> CommandAsync(CommandRequest request, CancellationToken ct) => Task.FromResult<string?>("WORDS");
        public async Task<string?> FixAsync(FixRequest request, CancellationToken ct)
        {
            lock (Asked) Asked.Add(request);
            await Task.Delay(delay, ct);
            return request.Text.Replace("meat", "meet");
        }
        public void Dispose() { }
    }

    [Fact]
    public async Task Phrases_are_cleaned_up_while_talking_and_only_the_last_is_left()
    {
        var ai = new Recorder(TimeSpan.FromMilliseconds(200));
        var draft = new LiveDraft(new Polisher(), ["QoreBit"], ai);
        var revised = new List<string>();
        draft.Revised += (_, p) => { lock (revised) revised.Add(p); };

        // Waits for the AI's answers rather than a set time: test machines can be slow.
        async Task Until(Func<bool> done) { for (var i = 0; i < 100 && !done(); i++) await Task.Delay(50); }
        draft.Update("Let's meat at noon.");
        await Until(() => draft.SoFar.Polished.Length > 0);
        Assert.Equal("Let's meet at noon.", draft.SoFar.Polished);
        draft.Update("Let's meat at noon. Bring the core bit deck.");
        await Until(() => { lock (revised) return revised.Count >= 2; });

        var done = await draft.FinishAsync("Let's meat at noon. Bring the core bit deck. And the meat plan.", TimeSpan.FromSeconds(3));
        Assert.Equal("Let's meet at noon. Bring the QoreBit deck. And the meet plan.", done.Text);
        Assert.Equal("Claude", done.FixedBy);
        Assert.Null(done.AiProblem);
        Assert.Equal(3, ai.Asked.Count);
        Assert.Equal("And the meat plan.", ai.Asked[2].Text); // only the new words went to the AI at the end
        Assert.Equal("Let's meet at noon. Bring the QoreBit deck.", ai.Asked[2].ContinuesFrom);
        Assert.Contains("carries straight on", AiPrompt.Message(ai.Asked[2]));
        Assert.Equal(3, revised.Count);
    }

    [Fact]
    public async Task A_slow_ai_leaves_the_rest_to_dilo()
    {
        // Far slower than the wait, so a build machine that stalls for seconds (it runs the voice engines alongside) can't
        // let both run out together and the AI's answer slip in.
        var ai = new Recorder(TimeSpan.FromMinutes(2));
        var draft = new LiveDraft(new Polisher(), ["QoreBit"], ai);
        var done = await draft.FinishAsync("We meat the core bit team.", TimeSpan.FromSeconds(1));
        Assert.Equal("We meat the QoreBit team.", done.Text);
        Assert.Equal("Your words", done.FixedBy);
        Assert.NotNull(done.AiProblem);
    }

    [Fact]
    public async Task Without_ai_only_your_words_are_fixed()
    {
        var draft = new LiveDraft(new Polisher(), ["QoreBit"], null);
        draft.Update("Hi core bit.");
        var done = await draft.FinishAsync("Hi core bit.", TimeSpan.FromSeconds(1));
        Assert.Equal("Hi QoreBit.", done.Text);
        Assert.Null(done.AiProblem);
    }
}

public sealed class AiAccountsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dilo-accounts-" + Guid.NewGuid().ToString("N"));
    private readonly string? _was = Environment.GetEnvironmentVariable("DILO_HOME");

    public AiAccountsTests() => Environment.SetEnvironmentVariable("DILO_HOME", _dir);

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("DILO_HOME", _was);
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void Accounts_are_added_picked_and_removed_apart_from_this_pcs_own()
    {
        Assert.Single(AiAccounts.List(AiChoice.Claude));
        Assert.True(AiAccounts.List(AiChoice.Claude)[0].IsThisPcs);
        Assert.Null(AiAccounts.List(AiChoice.Claude)[0].Env);

        var work = AiAccounts.Add(AiChoice.Claude);
        var gpt = AiAccounts.Add(AiChoice.ChatGpt);
        Assert.Equal(2, AiAccounts.List(AiChoice.Claude).Count);
        Assert.Equal(2, AiAccounts.List(AiChoice.ChatGpt).Count);
        Assert.Equal(work.Folder, AiAccounts.Find(AiChoice.Claude, work.Id).Env!["CLAUDE_CONFIG_DIR"]);
        Assert.Equal(gpt.Folder, AiAccounts.Find(AiChoice.ChatGpt, gpt.Id).Env!["CODEX_HOME"]);
        Assert.True(AiAccounts.Find(AiChoice.Claude, "gone").IsThisPcs); // a missing one falls back to this PC's

        File.WriteAllText(Path.Combine(work.Folder!, ".claude.json"), """{"oauthAccount":{"emailAddress":"work@example.com"}}""");
        Assert.Equal("work@example.com", AiAccounts.EmailOf(work));
        var payload = Convert.ToBase64String("""{"email":"me@example.com"}"""u8.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        File.WriteAllText(Path.Combine(gpt.Folder!, "auth.json"), "{\"tokens\":{\"id_token\":\"x." + payload + ".y\"}}");
        Assert.Equal("me@example.com", AiAccounts.EmailOf(gpt));

        AiAccounts.Remove(work);
        Assert.Single(AiAccounts.List(AiChoice.Claude));
        AiAccounts.Remove(AiAccounts.List(AiChoice.Claude)[0]); // this PC's own: nothing happens
        Assert.Single(AiAccounts.List(AiChoice.Claude));
    }
}
