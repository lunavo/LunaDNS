using System.Xml.Linq;
using LunaDns.Platform.Windows.Install;

namespace LunaDns.Platform.Windows.Tests.Install;

public sealed class AutostartTaskDefinitionTests
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
    private const string Exe = @"C:\Program Files\LunaDNS\LunaDNS.exe";
    private const string Sid = "S-1-5-21-1111111111-2222222222-3333333333-1001";

    private static XElement Root() => XDocument.Parse(AutostartTaskDefinition.BuildXml(Exe, Sid)).Root!;

    /// <summary>Mỗi người dùng một task: task chung cả máy thì người thứ hai bật sẽ ghi đè (và tắt sẽ xoá) task của người kia.</summary>
    [Fact]
    public void Task_name_is_per_user_under_the_LunaDNS_folder()
    {
        Assert.Equal(@"\LunaDNS\Autostart-" + Sid, AutostartTaskDefinition.TaskNameFor(Sid));
        Assert.NotEqual(AutostartTaskDefinition.TaskNameFor(Sid), AutostartTaskDefinition.TaskNameFor("S-1-5-21-1111111111-2222222222-3333333333-1002"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Luna")]
    [InlineData(@"S-1-5-21\..\Cleanup")]
    public void Task_name_rejects_what_is_not_a_sid(string sid)
    {
        Assert.Throws<ArgumentException>(() => AutostartTaskDefinition.TaskNameFor(sid));
    }

    [Fact]
    public void Store_uses_the_task_of_the_current_user()
    {
        var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;

        Assert.Equal(AutostartTaskDefinition.TaskNameFor(sid), new SchtasksAutostartTaskStore(Path.GetTempPath()).TaskName);
    }

    [Fact]
    public void Declares_utf16_for_schtasks()
    {
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"UTF-16\"?>", AutostartTaskDefinition.BuildXml(Exe, Sid));
    }

    [Fact]
    public void Logon_trigger_is_for_the_current_user_only_and_delayed_ten_seconds()
    {
        var trigger = Root().Element(Ns + "Triggers")!.Elements().Single();

        Assert.Equal("LogonTrigger", trigger.Name.LocalName);
        Assert.Equal(Sid, trigger.Element(Ns + "UserId")!.Value);
        Assert.Equal("PT10S", trigger.Element(Ns + "Delay")!.Value);
        Assert.Equal("true", trigger.Element(Ns + "Enabled")!.Value);
    }

    [Fact]
    public void Runs_elevated_in_the_interactive_session_without_uac_prompt()
    {
        var principal = Root().Element(Ns + "Principals")!.Element(Ns + "Principal")!;

        Assert.Equal(Sid, principal.Element(Ns + "UserId")!.Value);
        Assert.Equal("InteractiveToken", principal.Element(Ns + "LogonType")!.Value);
        Assert.Equal("HighestAvailable", principal.Element(Ns + "RunLevel")!.Value);
    }

    [Fact]
    public void Has_no_time_limit_and_ignores_a_second_instance()
    {
        var settings = Root().Element(Ns + "Settings")!;

        Assert.Equal("PT0S", settings.Element(Ns + "ExecutionTimeLimit")!.Value);
        Assert.Equal("IgnoreNew", settings.Element(Ns + "MultipleInstancesPolicy")!.Value);
        Assert.Equal("false", settings.Element(Ns + "DisallowStartIfOnBatteries")!.Value);
        Assert.Equal("false", settings.Element(Ns + "StopIfGoingOnBatteries")!.Value);
    }

    [Fact]
    public void Runs_at_normal_process_priority_not_the_task_scheduler_default_below_normal()
    {
        Assert.Equal("4", Root().Element(Ns + "Settings")!.Element(Ns + "Priority")!.Value);
    }

    [Theory]
    [InlineData(@"C:\Program Files\LunaDNS\LunaDNS.exe", @"C:\Program Files\LunaDNS\LunaDNS.exe")]
    [InlineData(@"c:\program files\lunadns\lunadns.exe", @"C:\Program Files\LunaDNS\LunaDNS.exe")]
    [InlineData(@"C:\Users\L?u V?\LunaDNS\LunaDNS.exe", @"C:\Users\Lưu Võ\LunaDNS\LunaDNS.exe")] // stdout schtasks theo code page OEM
    [InlineData(@"C:\Games\?\LunaDNS.exe", @"C:\Games\😀\LunaDNS.exe")] // cặp surrogate có thể thành một dấu ?
    [InlineData(@"C:\Games\??\LunaDNS.exe", @"C:\Games\😀\LunaDNS.exe")]
    public void Registered_exe_matches_with_question_marks_standing_for_any_character(string registered, string exe)
    {
        Assert.True(AutostartTaskDefinition.SameExe(registered, exe));
    }

    [Theory]
    [InlineData(@"D:\old\LunaDNS.exe", @"C:\Program Files\LunaDNS\LunaDNS.exe")]
    [InlineData(@"C:\Users\L?u\LunaDNS.exe", @"C:\Users\Lưu Võ\LunaDNS.exe")]
    [InlineData(@"C:\Users\L?u V?\LunaDNS.exe", @"C:\Users\Lưu\LunaDNS.exe")]
    [InlineData(@"C:\LunaDNS.exe", @"C:\Luna?.exe")] // dấu ? chỉ là ký tự đại diện ở bản đọc được
    public void Different_exe_does_not_match(string registered, string exe)
    {
        Assert.False(AutostartTaskDefinition.SameExe(registered, exe));
    }

    [Fact]
    public void Executes_quoted_exe_minimized()
    {
        var exec = Root().Element(Ns + "Actions")!.Element(Ns + "Exec")!;

        Assert.Equal($"\"{Exe}\"", exec.Element(Ns + "Command")!.Value);
        Assert.Equal("--minimized", exec.Element(Ns + "Arguments")!.Value);
    }

    [Fact]
    public void Exe_round_trips_through_the_xml()
    {
        Assert.Equal(Exe, AutostartTaskDefinition.ExeFromXml(AutostartTaskDefinition.BuildXml(Exe, Sid)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not xml")]
    [InlineData("<Task xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"/>")]
    public void Exe_from_unreadable_xml_is_null(string xml)
    {
        Assert.Null(AutostartTaskDefinition.ExeFromXml(xml));
    }

    [Fact]
    public void Rejects_relative_path_and_empty_sid()
    {
        Assert.Throws<ArgumentException>(() => AutostartTaskDefinition.BuildXml("LunaDNS.exe", Sid));
        Assert.Throws<ArgumentException>(() => AutostartTaskDefinition.BuildXml(Exe, ""));
    }
}
