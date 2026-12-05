namespace LunaDns.App.Tests.MacOS;

public sealed class MacFlagMessageTests
{
    [Theory]
    [InlineData("--cleanup", "sudo lunadns cleanup")]
    [InlineData("--install-system", "sudo lunadns install")]
    [InlineData("--uninstall", "sudo lunadns uninstall")]
    public void Windows_only_flags_explain_the_macos_command(string flag, string command)
    {
        var message = Program.FlagMessage(CommandLine.Parse([flag]));

        Assert.Contains(flag, message, StringComparison.Ordinal);
        Assert.Contains("chỉ dành cho Windows", message, StringComparison.Ordinal);
        Assert.Contains(command, message, StringComparison.Ordinal);
    }

    [Fact]
    public void Unknown_flag_points_to_help()
    {
        Assert.Contains("--report", Program.FlagMessage(CommandLine.Parse(["--bogus"])), StringComparison.Ordinal);
    }
}
