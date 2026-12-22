namespace Dilo.Core.Text;

/// <summary>
/// Everyday English words. A name the person added ("Afina", "Tony") never replaces these just because they sound
/// alike ("a fine", "tiny"), and one correction in the pill doesn't turn one of them into another for good.
/// </summary>
public static class CommonWords
{
    private static readonly HashSet<string> All = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "about", "above", "across", "act", "add", "after", "again", "against", "age", "ago", "air", "all", "almost", "alone", "along", "already",
        "also", "always", "am", "among", "an", "and", "another", "answer", "any", "anything", "are", "area", "around", "as", "ask", "at", "away",
        "back", "bad", "be", "because", "been", "before", "began", "begin", "behind", "being", "below", "best", "better", "between", "big", "bit",
        "black", "blue", "body", "book", "both", "box", "bring", "but", "buy", "by", "call", "came", "can", "car", "care", "case", "change", "check",
        "city", "clean", "clear", "close", "cold", "come", "could", "cut", "day", "deal", "did", "do", "does", "done", "door", "down", "draw", "drive",
        "each", "early", "easy", "eat", "end", "enough", "even", "ever", "every", "eye", "face", "fact", "fall", "far", "fast", "feel", "few", "file",
        "fill", "find", "fine", "fire", "first", "five", "follow", "food", "for", "form", "found", "four", "free", "friend", "from", "full", "game",
        "gave", "get", "give", "go", "goes", "gone", "good", "got", "great", "green", "group", "grow", "had", "half", "hand", "hard", "has", "have",
        "he", "head", "hear", "heard", "help", "her", "here", "high", "him", "his", "hold", "home", "hope", "hot", "hour", "house", "how", "i", "idea",
        "if", "in", "into", "is", "it", "its", "it's", "job", "just", "keep", "kind", "knew", "know", "land", "large", "last", "late", "later", "lead",
        "learn", "least", "leave", "left", "less", "let", "letter", "life", "light", "like", "line", "list", "little", "live", "long", "look", "lot",
        "love", "low", "made", "mail", "main", "make", "man", "many", "mark", "may", "me", "mean", "meet", "men", "might", "mind", "mine", "miss",
        "money", "month", "more", "most", "move", "much", "must", "my", "name", "near", "need", "never", "new", "next", "nice", "night", "no", "none",
        "not", "note", "nothing", "now", "number", "of", "off", "often", "old", "on", "once", "one", "only", "open", "or", "order", "other", "our",
        "out", "over", "own", "page", "paper", "part", "past", "pay", "people", "place", "plan", "play", "point", "put", "question", "quick", "quite",
        "read", "ready", "real", "really", "red", "rest", "right", "road", "room", "run", "said", "same", "saw", "say", "says", "see", "seem", "seen",
        "send", "sent", "set", "she", "short", "should", "show", "side", "since", "six", "small", "so", "some", "soon", "sound", "start", "state",
        "still", "stop", "story", "such", "sure", "take", "talk", "team", "tell", "ten", "than", "thank", "thanks", "that", "the", "their", "them",
        "then", "there", "these", "they", "thing", "think", "this", "those", "though", "three", "through", "time", "tiny", "to", "today", "together",
        "told", "tone", "too", "took", "top", "try", "turn", "two", "under", "until", "up", "us", "use", "used", "very", "wait", "walk", "want", "was",
        "watch", "water", "way", "we", "week", "well", "went", "were", "what", "when", "where", "which", "while", "white", "who", "whole", "why",
        "will", "with", "without", "word", "work", "world", "would", "write", "year", "yes", "yet", "you", "young", "your", "you're", "they're",
        "we're", "weather", "whether", "hear", "here", "buy", "bye", "right", "write", "know", "no", "won", "one", "for", "four", "eight", "ate",
        "sea", "see", "son", "sun", "wait", "weight", "week", "weak", "hour", "our", "mail", "male", "plain", "plane", "break", "brake", "peace",
        "piece", "whose", "who's", "accept", "except", "affect", "effect", "lose", "loose", "bit", "done", "please", "sorry", "okay", "tomorrow",
    };

    public static bool Has(string word) => All.Contains(word.Trim());

    /// <summary>Every word of it is an everyday one.</summary>
    public static bool AllOf(string words) =>
        words.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } parts && parts.All(p => All.Contains(p.Trim('.', ',', '!', '?', ';', ':')));
}
