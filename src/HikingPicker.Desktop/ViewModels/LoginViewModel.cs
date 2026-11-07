using System.Collections.ObjectModel;
using System.Windows.Input;
using HikingPicker.BLL;

namespace HikingPicker.Desktop.ViewModels;

/// <summary>登录 / 注册 / 游客入口。所有校验都走业务层 UserSession。</summary>
public sealed class LoginViewModel : ViewModelBase
{
    private readonly UserSession _session;
    private string _userName = string.Empty;
    private string _displayName = string.Empty;
    private string _password = string.Empty;
    private string _confirmPassword = string.Empty;
    private string _errorText = string.Empty;
    private bool _isRegisterMode;

    public LoginViewModel(UserSession session)
    {
        _session = session;
        UserName = session.LastUserName == HikingPicker.Models.UserPreference.GuestUserName
            ? string.Empty
            : session.LastUserName ?? string.Empty;

        foreach (var user in session.Users) UserNames.Add(new UserChip(user.UserName, this));

        LoginCommand = new RelayCommand(_ => DoLogin());
        RegisterCommand = new RelayCommand(_ => DoRegister());
        GuestCommand = new RelayCommand(_ => DoGuest());
        ToggleModeCommand = new RelayCommand(_ => IsRegisterMode = !IsRegisterMode);
        PickUserCommand = new RelayCommand(p =>
        {
            if (p is string name) { UserName = name; IsRegisterMode = false; ErrorText = string.Empty; }
        });
    }

    public event Action? SignedIn;

    public ObservableCollection<UserChip> UserNames { get; } = new();

    public string UserName
    {
        get => _userName;
        set => SetField(ref _userName, value);
    }

    public string DisplayName
    {
        get => _displayName;
        set => SetField(ref _displayName, value);
    }

    public string Password
    {
        get => _password;
        set => SetField(ref _password, value);
    }

    public string ConfirmPassword
    {
        get => _confirmPassword;
        set => SetField(ref _confirmPassword, value);
    }

    public string ErrorText
    {
        get => _errorText;
        set
        {
            if (SetField(ref _errorText, value)) OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorText);

    public bool IsRegisterMode
    {
        get => _isRegisterMode;
        set
        {
            if (!SetField(ref _isRegisterMode, value)) return;
            ErrorText = string.Empty;
            Password = string.Empty;
            ConfirmPassword = string.Empty;
            OnPropertyChanged(nameof(IsLoginMode));
            OnPropertyChanged(nameof(TitleText));
            OnPropertyChanged(nameof(PrimaryButtonText));
            OnPropertyChanged(nameof(SwitchButtonText));
        }
    }

    public bool IsLoginMode => !IsRegisterMode;
    public string TitleText => IsRegisterMode ? "创建我的账户" : "欢迎回来";
    public string PrimaryButtonText => IsRegisterMode ? "创建并登录" : "登 录";
    public string SwitchButtonText => IsRegisterMode ? "已有账户？去登录" : "还没有账户？注册一个";
    public bool HasExistingUsers => UserNames.Count > 0;

    public string BrandCaption =>
        "登录后自动记住你的筛选条件、候选清单、最近查看和每条线路选过的登山路线；换台设备不会同步，数据只留在这台电脑。";

    public ICommand LoginCommand { get; }
    public ICommand RegisterCommand { get; }
    public ICommand GuestCommand { get; }
    public ICommand ToggleModeCommand { get; }
    public ICommand PickUserCommand { get; }

    private void DoLogin()
    {
        var error = _session.Login(UserName, Password);
        if (error is not null) { ErrorText = error; return; }
        ErrorText = string.Empty;
        SignedIn?.Invoke();
    }

    private void DoRegister()
    {
        if (Password != ConfirmPassword) { ErrorText = "两次输入的密码不一致"; return; }
        var error = _session.Register(UserName, DisplayName, Password);
        if (error is not null) { ErrorText = error; return; }
        ErrorText = string.Empty;
        SignedIn?.Invoke();
    }

    private void DoGuest()
    {
        _session.LoginAsGuest();
        ErrorText = string.Empty;
        SignedIn?.Invoke();
    }
}

/// <summary>已有账户的快捷选择按钮。</summary>
public sealed class UserChip
{
    private readonly LoginViewModel _owner;

    public UserChip(string name, LoginViewModel owner)
    {
        Name = name;
        _owner = owner;
        SelectCommand = new RelayCommand(_ => _owner.PickUserCommand.Execute(name));
    }

    public string Name { get; }
    public ICommand SelectCommand { get; }
}
