using AuthBridge.Core.Configuration;
using AuthBridge.Core.Services;

namespace AuthBridge.UI.WinForms.Forms;

public class SettingsForm : Form
{
    private readonly AppSettings _settings;
    private readonly NumericUpDown _portInput;
    private readonly CheckBox _autoStartCheck;
    private readonly CheckBox _startWithWindowsCheck;
    private readonly CheckBox _minimizeToTrayCheck;
    private readonly ComboBox _loadBalanceCombo;
    private readonly NumericUpDown _timeoutInput;

    public SettingsForm(AppSettings settings)
    {
        _settings = settings;

        Text = "AuthBridge - Settings";
        Size = new Size(400, 400);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 8,
            Padding = new Padding(10)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));

        layout.Controls.Add(new Label { Text = "Proxy Port:", Anchor = AnchorStyles.Left }, 0, 0);
        _portInput = new NumericUpDown { Minimum = 1024, Maximum = 65535, Value = _settings.ProxyPort, Width = 100 };
        layout.Controls.Add(_portInput, 1, 0);

        layout.Controls.Add(new Label { Text = "Request Timeout (sec):", Anchor = AnchorStyles.Left }, 0, 1);
        _timeoutInput = new NumericUpDown { Minimum = 10, Maximum = 600, Value = _settings.RequestTimeoutSeconds, Width = 100 };
        layout.Controls.Add(_timeoutInput, 1, 1);

        layout.Controls.Add(new Label { Text = "Load Balance:", Anchor = AnchorStyles.Left }, 0, 2);
        _loadBalanceCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
        foreach (var strategy in Enum.GetValues<LoadBalanceStrategy>())
            _loadBalanceCombo.Items.Add(strategy);
        _loadBalanceCombo.SelectedItem = _settings.LoadBalanceStrategy;
        layout.Controls.Add(_loadBalanceCombo, 1, 2);

        _autoStartCheck = new CheckBox { Text = "Auto-start server on launch", Checked = _settings.AutoStart };
        layout.Controls.Add(_autoStartCheck, 0, 3);
        layout.SetColumnSpan(_autoStartCheck, 2);

        _startWithWindowsCheck = new CheckBox { Text = "Start with Windows", Checked = AutoStartManager.IsAutoStartEnabled() };
        layout.Controls.Add(_startWithWindowsCheck, 0, 4);
        layout.SetColumnSpan(_startWithWindowsCheck, 2);

        _minimizeToTrayCheck = new CheckBox { Text = "Minimize to system tray", Checked = _settings.MinimizeToTray };
        layout.Controls.Add(_minimizeToTrayCheck, 0, 5);
        layout.SetColumnSpan(_minimizeToTrayCheck, 2);

        var buttonPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 50,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(10)
        };

        var cancelBtn = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 80 };
        var saveBtn = new Button { Text = "Save", Width = 80 };
        saveBtn.Click += OnSave;

        buttonPanel.Controls.Add(cancelBtn);
        buttonPanel.Controls.Add(saveBtn);

        Controls.Add(layout);
        Controls.Add(buttonPanel);

        AcceptButton = saveBtn;
        CancelButton = cancelBtn;
    }

    private void OnSave(object? sender, EventArgs e)
    {
        _settings.ProxyPort = (int)_portInput.Value;
        _settings.RequestTimeoutSeconds = (int)_timeoutInput.Value;
        _settings.LoadBalanceStrategy = (LoadBalanceStrategy)_loadBalanceCombo.SelectedItem!;
        _settings.AutoStart = _autoStartCheck.Checked;
        _settings.MinimizeToTray = _minimizeToTrayCheck.Checked;

        AutoStartManager.SetAutoStart(_startWithWindowsCheck.Checked);

        DialogResult = DialogResult.OK;
        Close();
    }
}