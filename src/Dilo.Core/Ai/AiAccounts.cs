using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dilo.Core.Storage;

namespace Dilo.Core.Ai;

/// <summary>
/// One account Dilo can use for an AI. <see cref="Id"/> null is the account Claude Code (or Codex) itself is
/// signed in to on this PC; any other is one added in Dilo, which keeps its sign-in in its own folder, so
/// several accounts can sit side by side (a personal and a work one, say).
/// </summary>
public sealed record AiAccount(AiChoice Ai, string? Id, string? Folder)
{
    public bool IsThisPcs => Id is null;

    /// <summary>What the AI's app needs to use this account: its own settings folder.</summary>
    public IReadOnlyDictionary<string, string>? Env => Folder is null ? null
        : Ai == AiChoice.ChatGpt ? new Dictionary<string, string> { ["CODEX_HOME"] = Folder }
        : new Dictionary<string, string> { ["CLAUDE_CONFIG_DIR"] = Folder };
}

/// <summary>The accounts added in Dilo, kept under Dilo's own folder (accounts\claude-…, accounts\chatgpt-…).</summary>
public static class AiAccounts
{
    public static string Root => Path.Combine(DiloPaths.Root, "accounts");

    private static string Prefix(AiChoice ai) => ai == AiChoice.ChatGpt ? "chatgpt-" : "claude-";

    /// <summary>This PC's own sign-in first, then the ones added in Dilo, oldest first.</summary>
    public static IReadOnlyList<AiAccount> List(AiChoice ai)
    {
        var list = new List<AiAccount> { new(ai, null, null) };
        if (Directory.Exists(Root))
            list.AddRange(new DirectoryInfo(Root).GetDirectories(Prefix(ai) + "*").OrderBy(d => d.CreationTimeUtc)
                .Select(d => new AiAccount(ai, d.Name, d.FullName)));
        return list;
    }

    public static AiAccount Find(AiChoice ai, string? id) =>
        List(ai).FirstOrDefault(a => a.Id == id) ?? new AiAccount(ai, null, null);

    /// <summary>A new, empty account folder, ready to sign in to.</summary>
    public static AiAccount Add(AiChoice ai)
    {
        var id = Prefix(ai) + DateTime.UtcNow.ToString("yyyyMMddHHmmss") + "-" + Guid.NewGuid().ToString("N")[..4];
        var folder = Path.Combine(Root, id);
        Directory.CreateDirectory(folder);
        return new AiAccount(ai, id, folder);
    }

    /// <summary>Forgets an account added in Dilo (its sign-in goes with its folder). This PC's own one stays.</summary>
    public static void Remove(AiAccount account)
    {
        if (account.Folder is null) return;
        try { Directory.Delete(account.Folder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// The email the account is signed in with, as the AI's app saved it; null when it can't be read.
    /// Claude Code keeps it in .claude.json; Codex in auth.json, inside the sign-in token.
    /// </summary>
    public static string? EmailOf(AiAccount a)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        try
        {
            if (a.Ai == AiChoice.ChatGpt)
            {
                var dir = a.Folder ?? Environment.GetEnvironmentVariable("CODEX_HOME") ?? Path.Combine(home, ".codex");
                var file = Path.Combine(dir, "auth.json");
                if (!File.Exists(file)) return null;
                var token = JsonNode.Parse(File.ReadAllText(file))?["tokens"]?["id_token"]?.ToString();
                return token is null ? null : EmailInToken(token);
            }
            var config = a.Folder is not null ? Path.Combine(a.Folder, ".claude.json")
                : Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") is { Length: > 0 } custom ? Path.Combine(custom, ".claude.json")
                : Path.Combine(home, ".claude.json");
            if (!File.Exists(config)) return null;
            return JsonNode.Parse(File.ReadAllText(config))?["oauthAccount"]?["emailAddress"]?.ToString();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or FormatException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The "email" claim of a sign-in token (a JWT); the token is only read, never checked or sent.</summary>
    public static string? EmailInToken(string jwt)
    {
        var parts = jwt.Split('.');
        if (parts.Length < 2) return null;
        var p = parts[1].Replace('-', '+').Replace('_', '/');
        p = p.PadRight(p.Length + (4 - p.Length % 4) % 4, '=');
        var json = JsonNode.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(p)));
        return json?["email"]?.ToString();
    }
}
