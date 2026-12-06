using System.Security.AccessControl;
using System.Security.Principal;
using LunaDns.App.Updates;
using LunaDns.Platform.Windows.Install;

namespace LunaDns.App.Tests;

public sealed class UpdateFolderAclTests
{
    private static void AssertUsersReadOnly(DirectorySecurity security)
    {
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>();
        var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        Assert.All(rules.Where(r => r.IdentityReference == users), r => Assert.Equal(0, (int)(r.FileSystemRights & (FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.Delete))));
        Assert.True(security.AreAccessRulesProtected);
    }

    // DACL mà PlatformInfo.CreateUpdateFolder áp lên thư mục (chạy được cả khi không phải admin).
    [Fact]
    public void Update_folder_acl_grants_users_read_only() => AssertUsersReadOnly(DataDirectoryAcl.Build());

    // Owner = Administrators chỉ gán được khi đang chạy elevated (Setup/app cài bằng admin); không thì bỏ qua phần tạo thật.
    [Fact]
    public void Created_update_folder_grants_users_read_only()
    {
        if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) return;
        using var temp = new TempDirectory();
        var folder = new UpdateFolder(Path.Combine(temp.Path, "updates"), p => new DirectoryInfo(p).Create(DataDirectoryAcl.Build()));
        folder.Reset();
        AssertUsersReadOnly(new DirectoryInfo(folder.Path).GetAccessControl());
    }
}
