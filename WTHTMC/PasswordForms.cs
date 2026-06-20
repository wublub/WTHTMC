namespace WTHTMC;

internal sealed class PasswordDialog : Form
{
    private readonly TextBox _passwordBox = new();
    private readonly AppConfig _config;
    private readonly Label _errorLabel = new();

    private PasswordDialog(AppConfig config, string title, string message)
    {
        _config = config;
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ClientSize = new Size(420, 210);
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Font = Theme.UiFont;

        var titleLabel = new Label
        {
            Text = message,
            AutoSize = false,
            Location = new Point(24, 22),
            Size = new Size(372, 48),
            Font = Theme.TitleFont,
            ForeColor = Theme.Text
        };

        _passwordBox.Location = new Point(24, 86);
        _passwordBox.Size = new Size(372, 32);
        _passwordBox.PasswordChar = '●';
        _passwordBox.BackColor = Theme.Surface;
        _passwordBox.ForeColor = Theme.Text;
        _passwordBox.BorderStyle = BorderStyle.FixedSingle;
        _passwordBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                TryAccept();
            }
        };

        _errorLabel.Location = new Point(24, 124);
        _errorLabel.Size = new Size(372, 24);
        _errorLabel.ForeColor = Theme.Danger;

        var okButton = Theme.CreateButton("确认", Theme.Accent);
        okButton.Location = new Point(206, 158);
        okButton.Click += (_, _) => TryAccept();

        var cancelButton = Theme.CreateButton("取消", Theme.MutedSurface);
        cancelButton.Location = new Point(306, 158);
        cancelButton.Click += (_, _) => DialogResult = DialogResult.Cancel;

        Controls.AddRange(new Control[] { titleLabel, _passwordBox, _errorLabel, okButton, cancelButton });
    }

    public static bool Confirm(IWin32Window owner, AppConfig config, string message)
    {
        using var dialog = new PasswordDialog(config, "密码确认", message);
        return dialog.ShowDialog(owner) == DialogResult.OK;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _passwordBox.Focus();
    }

    private void TryAccept()
    {
        if (_config.VerifyPassword(_passwordBox.Text))
        {
            DialogResult = DialogResult.OK;
            return;
        }

        _errorLabel.Text = "密码不正确。";
        _passwordBox.SelectAll();
        _passwordBox.Focus();
    }
}

internal sealed class PasswordSetupForm : Form
{
    private readonly TextBox _passwordBox = new();
    private readonly TextBox _confirmBox = new();
    private readonly Label _errorLabel = new();

    private PasswordSetupForm()
    {
        Text = $"设置 {AppIdentity.Name} 密码";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ClientSize = new Size(460, 286);
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Font = Theme.UiFont;

        var titleLabel = new Label
        {
            Text = "设置退出和停止监测密码",
            Location = new Point(26, 24),
            Size = new Size(408, 34),
            Font = Theme.TitleFont,
            ForeColor = Theme.Text
        };

        var hintLabel = new Label
        {
            Text = "停止监测、退出程序、修改密码都需要这个密码。",
            Location = new Point(28, 58),
            Size = new Size(408, 28),
            ForeColor = Theme.SubtleText
        };

        var passwordLabel = Theme.CreateFieldLabel("密码", 28, 100);
        _passwordBox.Location = new Point(28, 124);
        _passwordBox.Size = new Size(404, 32);
        _passwordBox.PasswordChar = '●';
        _passwordBox.BackColor = Theme.Surface;
        _passwordBox.ForeColor = Theme.Text;
        _passwordBox.BorderStyle = BorderStyle.FixedSingle;

        var confirmLabel = Theme.CreateFieldLabel("确认密码", 28, 162);
        _confirmBox.Location = new Point(28, 186);
        _confirmBox.Size = new Size(404, 32);
        _confirmBox.PasswordChar = '●';
        _confirmBox.BackColor = Theme.Surface;
        _confirmBox.ForeColor = Theme.Text;
        _confirmBox.BorderStyle = BorderStyle.FixedSingle;
        _confirmBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                TryAccept();
            }
        };

        _errorLabel.Location = new Point(28, 222);
        _errorLabel.Size = new Size(260, 24);
        _errorLabel.ForeColor = Theme.Danger;

        var okButton = Theme.CreateButton("保存", Theme.Accent);
        okButton.Location = new Point(232, 244);
        okButton.Click += (_, _) => TryAccept();

        var cancelButton = Theme.CreateButton("取消", Theme.MutedSurface);
        cancelButton.Location = new Point(332, 244);
        cancelButton.Click += (_, _) => DialogResult = DialogResult.Cancel;

        Controls.AddRange(new Control[]
        {
            titleLabel, hintLabel, passwordLabel, _passwordBox, confirmLabel, _confirmBox,
            _errorLabel, okButton, cancelButton
        });
    }

    public string? Password { get; private set; }

    public static PasswordSetupForm CreateFirstRun() => new();

    public static string? RequestNewPassword(IWin32Window owner)
    {
        using var form = new PasswordSetupForm();
        form.Text = $"修改 {AppIdentity.Name} 密码";
        return form.ShowDialog(owner) == DialogResult.OK ? form.Password : null;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _passwordBox.Focus();
    }

    private void TryAccept()
    {
        if (_passwordBox.Text.Length < 4)
        {
            _errorLabel.Text = "密码至少 4 位。";
            return;
        }

        if (_passwordBox.Text != _confirmBox.Text)
        {
            _errorLabel.Text = "两次输入不一致。";
            _confirmBox.SelectAll();
            _confirmBox.Focus();
            return;
        }

        Password = _passwordBox.Text;
        DialogResult = DialogResult.OK;
    }
}
