using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

using BusRoute.Core;
using BusRoute.Core.Data;
using BusRoute.Core.Model;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BusRoute.Gui.ViewModels;

/// <summary>
/// 账号和管理：登录、注册、退出，以及管理员才有的用户管理和数据管理。
/// 右上角按钮条上的账号按钮和“登录”“用户管理”“数据管理”三个小窗口都绑定到这里。
/// <para>
/// 题目要求普通用户和管理员进入不同的界面：不登录或普通用户只能查询；
/// 管理员登录后，账号菜单里多出用户管理、数据管理，线路和站点页上多出编辑按钮。
/// </para>
/// </summary>
public partial class AccountViewModel : ViewModelBase
{
    /// <summary>公交服务，用户和数据都通过它读写数据库。</summary>
    private readonly TransitService _service;

    /// <summary>线路和站点数据变了（导入、清空）以后调用，让主界面刷新。</summary>
    private readonly Action _dataChanged;

    /// <summary>
    /// 创建账号和管理的视图模型。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <param name="dataChanged">线路和站点数据变了以后调用。</param>
    public AccountViewModel(TransitService service, Action dataChanged)
    {
        _service = service;
        _dataChanged = dataChanged;
        Users = new ObservableCollection<UserRowViewModel>();
    }

    // ------------------------------------------------------------ 登录

    /// <summary>当前登录的账号；没登录时为 null。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoggedIn), nameof(IsLoggedOut), nameof(IsAdmin), nameof(AccountText))]
    public partial UserAccount? CurrentUser { get; set; }

    /// <summary>是否已经登录。</summary>
    public bool IsLoggedIn
    {
        get { return CurrentUser != null; }
    }

    /// <summary>是否还没登录。</summary>
    public bool IsLoggedOut
    {
        get { return CurrentUser == null; }
    }

    /// <summary>当前是不是管理员。</summary>
    public bool IsAdmin
    {
        get { return CurrentUser?.Role == UserRole.Admin; }
    }

    /// <summary>账号按钮上的字：登录以后是名字，管理员后面加“（管理员）”。</summary>
    public string AccountText
    {
        get
        {
            if (CurrentUser == null)
            {
                return "登录";
            }

            return CurrentUser.Role == UserRole.Admin ? CurrentUser.Name + "（管理员）" : CurrentUser.Name;
        }
    }

    /// <summary>默认账号的提示，登录窗口里显示。</summary>
    public string DefaultAccountsText
    {
        get
        {
            return "默认账号：管理员 " + SampleData.AdminName + " / " + SampleData.AdminPassword +
                "，普通用户 " + SampleData.UserName + " / " + SampleData.UserPassword;
        }
    }

    /// <summary>“登录”小窗口是否打开。</summary>
    [ObservableProperty]
    public partial bool IsLoginOpen { get; set; }

    /// <summary>登录窗口里输入的用户名。</summary>
    [ObservableProperty]
    public partial string LoginName { get; set; } = "";

    /// <summary>登录窗口里输入的密码。</summary>
    [ObservableProperty]
    public partial string LoginPassword { get; set; } = "";

    /// <summary>登录窗口里的提示，比如“用户名或密码错误”。</summary>
    [ObservableProperty]
    public partial string LoginMessage { get; set; } = "";

    /// <summary>
    /// 登录：用户名和密码对上了就记下当前账号，关掉登录窗口。
    /// </summary>
    [RelayCommand]
    private void Login()
    {
        UserAccount? user = _service.Database.CheckLogin(LoginName.Trim(), LoginPassword);
        if (user == null)
        {
            LoginMessage = "用户名或密码错误。";
            return;
        }

        CurrentUser = user;
        LoginPassword = "";
        LoginMessage = "";
        IsLoginOpen = false;
    }

    /// <summary>
    /// 注册一个普通用户，成功后直接登录。
    /// </summary>
    [RelayCommand]
    private void Register()
    {
        string name = LoginName.Trim();
        if (name.Length == 0 || LoginPassword.Length == 0)
        {
            LoginMessage = "请填写用户名和密码。";
            return;
        }

        try
        {
            _service.Database.AddUser(name, LoginPassword, UserRole.User);
        }
        catch (InvalidOperationException ex)
        {
            LoginMessage = ex.Message;
            return;
        }

        Login();
    }

    /// <summary>
    /// 打开“用户管理”小窗口（账号菜单里的一项）。
    /// </summary>
    [RelayCommand]
    private void OpenUsers()
    {
        IsUsersOpen = true;
    }

    /// <summary>
    /// 打开“数据管理”小窗口（账号菜单里的一项）。
    /// </summary>
    [RelayCommand]
    private void OpenData()
    {
        IsDataOpen = true;
    }

    /// <summary>
    /// 退出登录：管理用的小窗口一起关掉。
    /// </summary>
    [RelayCommand]
    private void Logout()
    {
        CurrentUser = null;
        IsUsersOpen = false;
        IsDataOpen = false;
    }

    // ------------------------------------------------------------ 用户管理

    /// <summary>“用户管理”小窗口是否打开。打开时重新读一遍用户列表。</summary>
    [ObservableProperty]
    public partial bool IsUsersOpen { get; set; }

    /// <summary>全部用户，每行一个。</summary>
    public ObservableCollection<UserRowViewModel> Users { get; }

    /// <summary>新增用户的用户名。</summary>
    [ObservableProperty]
    public partial string NewUserName { get; set; } = "";

    /// <summary>新增用户的密码。</summary>
    [ObservableProperty]
    public partial string NewUserPassword { get; set; } = "";

    /// <summary>新增的用户是不是管理员。</summary>
    [ObservableProperty]
    public partial bool NewUserIsAdmin { get; set; }

    /// <summary>用户管理窗口里的提示。</summary>
    [ObservableProperty]
    public partial string UsersMessage { get; set; } = "";

    /// <summary>
    /// 新增一个用户。
    /// </summary>
    [RelayCommand]
    private void AddUser()
    {
        string name = NewUserName.Trim();
        if (name.Length == 0 || NewUserPassword.Length == 0)
        {
            UsersMessage = "请填写用户名和密码。";
            return;
        }

        try
        {
            _service.Database.AddUser(name, NewUserPassword, NewUserIsAdmin ? UserRole.Admin : UserRole.User);
        }
        catch (InvalidOperationException ex)
        {
            UsersMessage = ex.Message;
            return;
        }

        UsersMessage = "已添加用户“" + name + "”。";
        NewUserName = "";
        NewUserPassword = "";
        NewUserIsAdmin = false;
        LoadUsers();
    }

    /// <summary>
    /// 删除一个用户（那一行已经确认过了）。
    /// </summary>
    /// <param name="row">那一行。</param>
    private void DeleteUser(UserRowViewModel row)
    {
        _service.Database.DeleteUser(row.Name);
        UsersMessage = "已删除用户“" + row.Name + "”。";
        LoadUsers();
    }

    /// <summary>
    /// 用户管理窗口打开时，重新读一遍用户列表。
    /// </summary>
    /// <param name="value">是否打开。</param>
    partial void OnIsUsersOpenChanged(bool value)
    {
        if (value)
        {
            UsersMessage = "";
            LoadUsers();
        }
    }

    /// <summary>
    /// 从数据库读出全部用户，每个生成一行。自己那一行不能改身份、不能删。
    /// </summary>
    private void LoadUsers()
    {
        Users.Clear();
        foreach (UserAccount user in _service.Database.GetUsers())
        {
            bool isSelf = user.Name == CurrentUser?.Name;
            Users.Add(new UserRowViewModel(user, isSelf, (name, role) => _service.Database.UpdateUserRole(name, role), DeleteUser));
        }
    }

    // ------------------------------------------------------------ 数据管理

    /// <summary>“数据管理”小窗口是否打开。</summary>
    [ObservableProperty]
    public partial bool IsDataOpen { get; set; }

    /// <summary>导入前是否先清空现有的线路和站点（示例数据是编的，和真实数据混在一起会算出不存在的换乘）。</summary>
    [ObservableProperty]
    public partial bool ClearBeforeImport { get; set; } = true;

    /// <summary>“清空”按钮是否已经点过一次，正在等确认。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ClearText))]
    public partial bool IsConfirmingClear { get; set; }

    /// <summary>“清空”按钮上的字。</summary>
    public string ClearText
    {
        get { return IsConfirmingClear ? "确定清空？再点一次" : "清空全部线路和站点"; }
    }

    /// <summary>是否正在导入（导入上千条线路要一两秒），期间按钮不能点。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsBusy { get; set; }

    /// <summary>没在导入，按钮可以点。</summary>
    public bool IsIdle
    {
        get { return !IsBusy; }
    }

    /// <summary>数据管理窗口里的提示。</summary>
    [ObservableProperty]
    public partial string DataMessage { get; set; } = "";

    /// <summary>
    /// 从 JSON 文件导入线路和站点（线路文件和 OpenStreetMap 导出文件都可以）。在后台读文件，读完重新建图。
    /// </summary>
    /// <param name="path">文件路径。</param>
    /// <returns>表示导入过程的任务。</returns>
    public async Task ImportAsync(string path)
    {
        IsBusy = true;
        IsConfirmingClear = false;
        DataMessage = "正在导入 " + Path.GetFileName(path) + " ……";
        try
        {
            bool clear = ClearBeforeImport;
            ImportResult result = await Task.Run(() =>
            {
                if (clear)
                {
                    _service.Database.ClearTransitData();
                }

                return DataImporter.Import(_service.Database, path);
            });
            DataMessage = "导入完成：新增线路 " + result.LinesAdded + " 条，新增站点 " + result.StopsAdded + " 个；" +
                "已存在而跳过 " + result.LinesAlreadyExist + " 条，站点不足两个而无法使用 " + result.LinesUnusable + " 条。";
        }
        catch (IOException ex)
        {
            DataMessage = "读取文件失败：" + ex.Message;
        }
        catch (JsonException)
        {
            DataMessage = "文件不是合法的 JSON。";
        }
        catch (InvalidDataException ex)
        {
            DataMessage = ex.Message;
        }
        finally
        {
            // 即使中途失败，也可能已经清空或导入了一部分，统一刷新一次。
            _service.Reload();
            _dataChanged();
            IsBusy = false;
        }
    }

    /// <summary>
    /// 把全部线路和站点导出到 JSON 文件（以后可以再导入）。
    /// </summary>
    /// <param name="path">文件路径。</param>
    public void Export(string path)
    {
        IsConfirmingClear = false;
        try
        {
            int count = LineFile.Export(_service.Database, path);
            DataMessage = "已导出 " + count + " 条线路到 " + Path.GetFileName(path) + "。";
        }
        catch (IOException ex)
        {
            DataMessage = "写入文件失败：" + ex.Message;
        }
    }

    /// <summary>
    /// 清空全部线路和站点（用户不受影响）。第一次点只是要求确认，再点一次才真的清空。
    /// </summary>
    [RelayCommand]
    private void ClearData()
    {
        if (!IsConfirmingClear)
        {
            IsConfirmingClear = true;
            return;
        }

        IsConfirmingClear = false;
        _service.Database.ClearTransitData();
        _service.Reload();
        _dataChanged();
        DataMessage = "已清空全部线路和站点。";
    }

    /// <summary>
    /// 数据管理窗口打开或关闭时，清掉上次的提示和“等确认”的状态。
    /// </summary>
    /// <param name="value">是否打开。</param>
    partial void OnIsDataOpenChanged(bool value)
    {
        DataMessage = "";
        IsConfirmingClear = false;
    }
}

/// <summary>
/// 用户管理里的一行：用户名、是不是管理员（可以直接切换）、删除按钮。
/// </summary>
public partial class UserRowViewModel : ViewModelBase
{
    /// <summary>改身份时调用：用户名、新身份。</summary>
    private readonly Action<string, UserRole> _changeRole;

    /// <summary>确认删除以后调用。</summary>
    private readonly Action<UserRowViewModel> _delete;

    /// <summary>
    /// 创建一行。
    /// </summary>
    /// <param name="user">用户。</param>
    /// <param name="isSelf">是不是当前登录的管理员自己。</param>
    /// <param name="changeRole">改身份时调用。</param>
    /// <param name="delete">确认删除以后调用。</param>
    public UserRowViewModel(UserAccount user, bool isSelf, Action<string, UserRole> changeRole, Action<UserRowViewModel> delete)
    {
        Name = user.Name;
        IsSelf = isSelf;
        _changeRole = changeRole;
        _delete = delete;
        _isAdmin = user.Role == UserRole.Admin;
    }

    /// <summary>用户名。</summary>
    public string Name { get; }

    /// <summary>是不是当前登录的管理员自己：自己不能改身份、不能删。</summary>
    public bool IsSelf { get; }

    /// <summary>别人那一行才能改、能删。</summary>
    public bool CanEdit
    {
        get { return !IsSelf; }
    }

    /// <summary>名字后面的说明。</summary>
    public string Note
    {
        get { return IsSelf ? "（你自己）" : ""; }
    }

    /// <summary>是不是管理员。界面上的开关直接改它，改了马上写进数据库。</summary>
    public bool IsAdmin
    {
        get { return _isAdmin; }
        set
        {
            if (SetProperty(ref _isAdmin, value))
            {
                _changeRole(Name, value ? UserRole.Admin : UserRole.User);
            }
        }
    }

    /// <summary>删除按钮是否已经点过一次，正在等确认。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeleteText))]
    public partial bool IsConfirmingDelete { get; set; }

    /// <summary>删除按钮上的字。</summary>
    public string DeleteText
    {
        get { return IsConfirmingDelete ? "确定？" : "删除"; }
    }

    /// <summary>是不是管理员（<see cref="IsAdmin"/> 的存储）。</summary>
    private bool _isAdmin;

    /// <summary>
    /// 点删除：第一次只是让按钮变成“确定？”，再点一次才真的删。
    /// </summary>
    [RelayCommand]
    private void Delete()
    {
        if (!IsConfirmingDelete)
        {
            IsConfirmingDelete = true;
            return;
        }

        _delete(this);
    }
}