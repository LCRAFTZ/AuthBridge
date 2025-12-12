using AuthBridge.Proxy;

namespace AuthBridge.UI.WinForms.Forms;

public class LogsForm : Form
{
    private readonly RichTextBox _logBox;
    private readonly ProxyServer _proxyServer;
    private readonly int _maxLines = 1000;

    public LogsForm(ProxyServer proxyServer)
    {
        _proxyServer = proxyServer;

        Text = "AuthBridge - Logs";
        Size = new Size(700, 500);
        StartPosition = FormStartPosition.CenterScreen;

        _logBox = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            Font = new Font("Consolas", 9),
            BackColor = Color.FromArgb(30, 30, 30),
            ForeColor = Color.LightGray,
            WordWrap = false
        };

        var buttonPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 40,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(5)
        };

        var clearBtn = new Button { Text = "Clear", Width = 80 };
        clearBtn.Click += (s, e) => _logBox.Clear();

        var copyBtn = new Button { Text = "Copy All", Width = 80 };
        copyBtn.Click += (s, e) => Clipboard.SetText(_logBox.Text);

        buttonPanel.Controls.Add(clearBtn);
        buttonPanel.Controls.Add(copyBtn);

        Controls.Add(_logBox);
        Controls.Add(buttonPanel);

        _proxyServer.LogMessage += OnLogMessage;
        FormClosed += (s, e) => _proxyServer.LogMessage -= OnLogMessage;

        AppendLog("[INFO] Log viewer started");
    }

    private void OnLogMessage(object? sender, string message)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => AppendLog(message));
            return;
        }
        AppendLog(message);
    }

    private void AppendLog(string message)
    {
        if (_logBox.Lines.Length > _maxLines)
        {
            var lines = _logBox.Lines.Skip(_logBox.Lines.Length - _maxLines + 100).ToArray();
            _logBox.Lines = lines;
        }

        var color = Color.LightGray;
        if (message.Contains("Error", StringComparison.OrdinalIgnoreCase))
            color = Color.Salmon;
        else if (message.Contains("Warning", StringComparison.OrdinalIgnoreCase))
            color = Color.Yellow;
        else if (message.Contains("Starting") || message.Contains("Started"))
            color = Color.LightGreen;

        _logBox.SelectionStart = _logBox.TextLength;
        _logBox.SelectionColor = color;
        _logBox.AppendText(message + Environment.NewLine);
        _logBox.ScrollToCaret();
    }
}
