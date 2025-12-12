using AuthBridge.Core.Models;
using AuthBridge.Core.Services;
using AuthBridge.Gateways;
using AuthBridge.Security;

namespace AuthBridge.UI.WinForms.Forms;

public class AccountsForm : Form
{
    private readonly AccountManager _accountManager;
    private readonly TokenStorage _tokenStorage;
    private readonly List<IGateway> _gateways;
    private readonly ListView _accountsList;
    private readonly Button _addButton;
    private readonly Button _removeButton;
    private readonly Button _connectButton;
    private readonly ComboBox _providerCombo;

    public AccountsForm(AccountManager accountManager, TokenStorage tokenStorage, List<IGateway> gateways)
    {
        _accountManager = accountManager;
        _tokenStorage = tokenStorage;
        _gateways = gateways;

        Text = "AuthBridge - Accounts";
        Size = new Size(600, 450);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;

        _accountsList = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true
        };
        _accountsList.Columns.Add("Provider", 100);
        _accountsList.Columns.Add("Name", 150);
        _accountsList.Columns.Add("Status", 100);
        _accountsList.Columns.Add("Requests", 70);
        _accountsList.Columns.Add("Last Used", 120);

        var buttonPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 50,
            Padding = new Padding(10),
            FlowDirection = FlowDirection.LeftToRight
        };

        _providerCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 120
        };
        foreach (var gateway in _gateways)
            _providerCombo.Items.Add(gateway.ProviderName);
        if (_providerCombo.Items.Count > 0)
            _providerCombo.SelectedIndex = 0;

        _addButton = new Button { Text = "Add Account", Width = 100 };
        _addButton.Click += OnAddAccount;

        _connectButton = new Button { Text = "Connect", Width = 80 };
        _connectButton.Click += OnConnect;

        _removeButton = new Button { Text = "Remove", Width = 80 };
        _removeButton.Click += OnRemove;

        buttonPanel.Controls.Add(_providerCombo);
        buttonPanel.Controls.Add(_addButton);
        buttonPanel.Controls.Add(_connectButton);
        buttonPanel.Controls.Add(_removeButton);

        Controls.Add(_accountsList);
        Controls.Add(buttonPanel);

        RefreshAccounts();
        _accountManager.AccountStatusChanged += (s, a) => BeginInvoke(RefreshAccounts);
    }

    public void SelectAccount(string accountId)
    {
        foreach (ListViewItem item in _accountsList.Items)
        {
            var account = item.Tag as AccountInfo;
            if (account?.Id == accountId)
            {
                item.Selected = true;
                item.Focused = true;
                item.EnsureVisible();
                _accountsList.Focus();
                break;
            }
        }
    }

    private void RefreshAccounts()
    {
        _accountsList.Items.Clear();
        foreach (var account in _accountManager.GetAccounts())
        {
            var item = new ListViewItem(account.Provider);
            item.SubItems.Add(account.DisplayName);
            item.SubItems.Add(account.Status.ToString());
            item.SubItems.Add(account.RequestCount.ToString());
            item.SubItems.Add(account.LastUsed?.ToString("g") ?? "Never");
            item.Tag = account;
            item.BackColor = account.Status switch
            {
                AccountStatus.Connected => Color.LightGreen,
                AccountStatus.RateLimited => Color.LightYellow,
                AccountStatus.Error => Color.LightCoral,
                AccountStatus.Expired => Color.LightSalmon,
                _ => Color.White
            };
            _accountsList.Items.Add(item);
        }
    }

    private void OnAddAccount(object? sender, EventArgs e)
    {
        var provider = _providerCombo.SelectedItem?.ToString();
        if (string.IsNullOrEmpty(provider))
            return;

        using var dialog = new InputDialog("Add Account", "Enter a display name for this account:");
        if (dialog.ShowDialog() == DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.Value))
        {
            _accountManager.AddAccount(provider, dialog.Value);
            RefreshAccounts();
        }
    }

    private async void OnConnect(object? sender, EventArgs e)
    {
        if (_accountsList.SelectedItems.Count == 0)
            return;

        var tag = _accountsList.SelectedItems[0].Tag;
        if (tag == null)
            return;

        var account = (AccountInfo)tag;
        _accountManager.UpdateAccountStatus(account.Id, AccountStatus.Connecting);

        using var dialog = new CredentialInputDialog(account.Provider);
        if (dialog.ShowDialog() == DialogResult.OK)
        {
            if (account.Provider.Equals("claude", StringComparison.OrdinalIgnoreCase))
            {
                _tokenStorage.StoreCookies(account.Id, new Dictionary<string, string>
                {
                    ["sessionKey"] = dialog.SessionKey ?? ""
                });
            }
            else
            {
                _tokenStorage.StoreToken(account.Id, new TokenData
                {
                    AccessToken = dialog.AccessToken ?? ""
                });
            }

            var gateway = _gateways.FirstOrDefault(g => g.ProviderName.Equals(account.Provider, StringComparison.OrdinalIgnoreCase));
            if (gateway != null && await gateway.ValidateCredentialsAsync(account.Id))
            {
                _accountManager.UpdateAccountStatus(account.Id, AccountStatus.Connected);
                MessageBox.Show("Account connected successfully!", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                _accountManager.UpdateAccountStatus(account.Id, AccountStatus.Error);
                MessageBox.Show("Failed to validate credentials", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        else
        {
            _accountManager.UpdateAccountStatus(account.Id, AccountStatus.Disconnected);
        }

        RefreshAccounts();
    }

    private void OnRemove(object? sender, EventArgs e)
    {
        if (_accountsList.SelectedItems.Count == 0)
            return;

        var tag = _accountsList.SelectedItems[0].Tag;
        if (tag == null)
            return;

        var account = (AccountInfo)tag;
        if (MessageBox.Show($"Remove account '{account.DisplayName}'?", "Confirm", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
        {
            _tokenStorage.RemoveAccount(account.Id);
            _accountManager.RemoveAccount(account.Id);
            RefreshAccounts();
        }
    }
}

public class InputDialog : Form
{
    private readonly TextBox _textBox;
    public string Value => _textBox.Text;

    public InputDialog(string title, string prompt)
    {
        Text = title;
        Size = new Size(350, 150);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;

        var label = new Label { Text = prompt, Left = 10, Top = 15, AutoSize = true };
        _textBox = new TextBox { Left = 10, Top = 40, Width = 310 };
        
        var okBtn = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 160, Top = 75, Width = 75 };
        var cancelBtn = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 245, Top = 75, Width = 75 };

        AcceptButton = okBtn;
        CancelButton = cancelBtn;
        Controls.AddRange(new Control[] { label, _textBox, okBtn, cancelBtn });
    }
}

public class CredentialInputDialog : Form
{
    public string? SessionKey { get; private set; }
    public string? AccessToken { get; private set; }

    public CredentialInputDialog(string provider)
    {
        Text = $"Connect {provider} Account";
        Size = new Size(450, 200);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;

        var isClaude = provider.Equals("claude", StringComparison.OrdinalIgnoreCase);
        
        var label = new Label
        {
            Text = isClaude 
                ? "Enter your Claude sessionKey cookie:\n(From browser DevTools > Application > Cookies)" 
                : "Enter your access token:\n(From browser DevTools > Network > Authorization header)",
            Left = 10, Top = 15, Width = 400, Height = 40
        };

        var textBox = new TextBox { Left = 10, Top = 60, Width = 410, PasswordChar = '*' };
        
        var showCheck = new CheckBox { Text = "Show", Left = 10, Top = 90, AutoSize = true };
        showCheck.CheckedChanged += (s, e) => textBox.PasswordChar = showCheck.Checked ? '\0' : '*';
        
        var okBtn = new Button { Text = "Connect", DialogResult = DialogResult.OK, Left = 260, Top = 120, Width = 75 };
        var cancelBtn = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 345, Top = 120, Width = 75 };

        okBtn.Click += (s, e) =>
        {
            if (isClaude)
                SessionKey = textBox.Text;
            else
                AccessToken = textBox.Text;
        };

        AcceptButton = okBtn;
        CancelButton = cancelBtn;
        Controls.AddRange(new Control[] { label, textBox, showCheck, okBtn, cancelBtn });
    }
}