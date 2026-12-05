using System.Text;
using LunaDns.Core.Hosts;
using Microsoft.Extensions.Logging.Abstractions;

namespace LunaDns.Core.Tests.Hosts;

public sealed class HostsOverrideReaderTests
{
    [Fact]
    public void Reads_through_the_supplied_source()
    {
        var reader = new HostsOverrideReader(() => Encoding.UTF8.GetBytes("1.2.3.4 steamcommunity.com\n"), NullLogger.Instance);
        var result = reader.Read(["steamcommunity.com"]);
        Assert.Equal([new HostsOverride("steamcommunity.com", "1.2.3.4")], result.Entries);
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public void Read_failure_is_unreadable_not_thrown(Type exception)
    {
        var reader = new HostsOverrideReader(() => throw (Exception)Activator.CreateInstance(exception)!, NullLogger.Instance);
        var result = reader.Read(["steamcommunity.com"]);
        Assert.False(result.Readable);
    }

    [Fact]
    public void Configurator_exception_is_unreadable_too()
    {
        var reader = new HostsOverrideReader(
            () => throw new LunaDns.Core.Platform.ConfiguratorException(LunaDns.Core.Platform.ConfiguratorError.AccessDenied, "x"), NullLogger.Instance);
        Assert.False(reader.Read(["steamcommunity.com"]).Readable);
    }
}
