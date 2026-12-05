namespace LunaDns.MacCli.Tests;

public sealed class CliParserTests
{
    private static CliCommand Parse(params string[] args) => CliParser.Parse(args);

    [Fact]
    public void No_arguments_shows_help()
    {
        Assert.Equal(CliVerb.Help, Parse().Verb);
    }

    [Theory]
    [InlineData("--version")]
    [InlineData("-v")]
    [InlineData("version")]
    public void Version_flag_is_recognised(string flag)
    {
        Assert.Equal(CliVerb.Version, Parse(flag).Verb);
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    [InlineData("help")]
    public void Help_flags(string flag)
    {
        Assert.Equal(CliVerb.Help, Parse(flag).Verb);
    }

    [Fact]
    public void On_reads_proxy_options_in_any_order()
    {
        var plain = Parse("on");
        var both = Parse("on", "--allow-proxy-override", "--proxy");

        Assert.Equal(new CliCommand(CliVerb.On), plain);
        Assert.Equal(new CliCommand(CliVerb.On, Proxy: true, AllowProxyOverride: true), both);
        Assert.Equal(new CliCommand(CliVerb.Run, Proxy: true), Parse("run", "--proxy"));
    }

    [Theory]
    [InlineData("on", "--proxxy")]
    [InlineData("run", "--allow")]
    [InlineData("off", "--proxy")]
    [InlineData("status", "-x")]
    [InlineData("install", "--force")]
    [InlineData("daemon", "extra")]
    public void Unknown_option_or_extra_argument_is_an_error(params string[] args)
    {
        var parsed = Parse(args);

        Assert.Equal(CliVerb.Invalid, parsed.Verb);
        Assert.Contains(args[^1], parsed.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Unknown_command_is_an_error_naming_it()
    {
        var parsed = Parse("frobnicate");

        Assert.Equal(CliVerb.Invalid, parsed.Verb);
        Assert.Contains("frobnicate", parsed.Error, StringComparison.Ordinal);
        Assert.Equal(CliVerb.Invalid, Parse("--bogus").Verb);
    }

    [Theory]
    [InlineData("on", true)]
    [InlineData("off", false)]
    public void Auto_resume_takes_on_or_off(string value, bool enabled)
    {
        Assert.Equal(new CliCommand(CliVerb.AutoResume, Enabled: enabled), Parse("auto-resume", value));
    }

    [Theory]
    [InlineData("auto-resume")]
    [InlineData("auto-resume", "maybe")]
    [InlineData("auto-resume", "on", "off")]
    public void Auto_resume_with_bad_arguments_is_an_error(params string[] args)
    {
        Assert.Equal(CliVerb.Invalid, Parse(args).Verb);
    }

    [Theory]
    [InlineData("off", "Off")]
    [InlineData("status", "Status")]
    [InlineData("daemon", "Daemon")]
    [InlineData("cleanup", "Cleanup")]
    [InlineData("install", "Install")]
    [InlineData("uninstall", "Uninstall")]
    public void Plain_commands(string word, string verb)
    {
        Assert.Equal(new CliCommand(Enum.Parse<CliVerb>(verb)), Parse(word));
    }
}
