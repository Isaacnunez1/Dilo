using System.Text.Json.Nodes;
using Dilo.Core.Ai;

namespace Dilo.Core.Tests;

public sealed class AiModelsTests
{
    [Theory]
    [InlineData("claude-haiku-1-2", "Haiku 1.2")]
    [InlineData("claude-opus-3-20990101", "Opus 3")]
    [InlineData("claude-sonnet-1-2-20990101", "Sonnet 1.2")]
    [InlineData("something-else", "something-else")]
    public void Model_ids_read_like_names(string id, string name) => Assert.Equal(name, AiModels.Pretty(id));

    [Fact]
    public void The_model_asked_for_is_the_one_shown()
    {
        var result = JsonNode.Parse("""{"modelUsage":{"claude-haiku-1-2":{},"claude-opus-1-2":{}}}""");
        Assert.Equal("Opus 1.2", AiModels.FromResult(result, "opus"));
        Assert.Null(AiModels.FromResult(JsonNode.Parse("{}"), "opus"));
        Assert.Equal("haiku", AiModels.Find("no such model").Id);
    }

    [Theory]
    [InlineData(3, false, "See you at five.", 3)]
    [InlineData(3, true, "See you at five.", 5)]
    [InlineData(3, false, "Can you make that a bit shorter?", 6)]
    [InlineData(10, true, "Can you make that a bit shorter?", 10)]
    public void Slower_answers_get_more_time(double set, bool bigger, string heard, double seconds) =>
        Assert.Equal(seconds, AiModels.Wait(set, bigger, heard).TotalSeconds);

    [Fact]
    public void Codex_says_which_model_it_is_set_to()
    {
        var dir = Directory.CreateTempSubdirectory("dilo-codex-").FullName;
        Assert.Null(AiModels.CodexModel(dir));
        File.WriteAllText(Path.Combine(dir, "config.toml"), "# mine\nmodel = \"some-model\"\n[profiles.x]\nmodel = \"other\"\n");
        Assert.Equal("some-model", AiModels.CodexModel(dir));
        Directory.Delete(dir, true);
    }
}
