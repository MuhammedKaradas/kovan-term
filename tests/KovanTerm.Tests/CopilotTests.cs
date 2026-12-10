using KovanTerm.Services;
using KovanTerm.ViewModels;

namespace KovanTerm.Tests;

/// <summary>
/// GitHub Copilot CLI nodes. Copilot reports working / needs you / done itself over OSC 7501; Kovan adds the
/// profile, the pinned conversation and the trust prompt (ScreenRulesTests), during which Copilot reports idle.
/// </summary>
public sealed class CopilotTests
{
    [Theory]
    [InlineData(@"C:\Users\me\AppData\Roaming\npm\copilot.cmd")]
    [InlineData(@"C:\Program Files\Microsoft VS Code\bin\copilot-shim\copilot")]
    public void IsAnAgent(string path) => Assert.Equal("copilot", ScreenRules.AgentOfExecutable(path));

    [Fact]
    public void HasAProfile() => Assert.Contains(ProfileStore.Defaults, p => p.Id == "copilot" && p.Executable == "copilot");

    [Fact]
    public void A_conversation_is_pinned_unless_the_profile_picks_one()
    {
        const string id = "4f9c2a1e-77b0-4c1d-9a3e-2b8d6f0c1a55";
        Assert.Equal($"--session-id {id}", CopilotSessions.Arguments(id, "--model gpt-5"));
        Assert.Equal("", CopilotSessions.Arguments(id, "--continue"));
        Assert.Equal("", CopilotSessions.Arguments(id, "--resume=my-feature"));
        Assert.Equal("", CopilotSessions.Arguments(id, "--session-id 0cb916db-26aa-40f2-86b5-1ba81b225fd2"));
    }

    // Its approval prompt (copilot-permission.screen) highlights "1. Yes"
    [Fact]
    public void Allow_presses_1() => Assert.Equal("1", new TerminalNodeViewModel { Title = "c", CommandLine = "copilot" }.AllowKey);
}
