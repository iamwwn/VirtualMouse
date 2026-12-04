using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;
using VirtualMouse.Core;

namespace VirtualMouse.Server.Gui;

internal sealed class ServerForm : Form
{
    private const int LogLimit = 32_000;
    private readonly NumericUpDown port = new()
    {
        AccessibleName = "TCP 端口", Minimum = 1024, Maximum = 65535, Value = Protocol.DefaultPort
    };
    private readonly Button toggle = new() { AutoSize = true, Text = "启动服务" };
    private readonly CheckBox bluetooth = new() { AutoSize = true, Text = "启用蓝牙 RFCOMM" };
    private readonly Label status = new() { AutoSize = true, Text = "未启动" };
    private readonly TextBox addresses = new()
    {
        AccessibleName = "电脑 IPv4", ReadOnly = true, Multiline = true,
        ScrollBars = ScrollBars.Vertical, Height = 64
    };
    private readonly TextBox pairingCode = new() { AccessibleName = "配对码", ReadOnly = true };
    private readonly TextBox log = new()
    {
        AccessibleName = "连接日志", Dock = DockStyle.Fill, Multiline = true,
        ReadOnly = true, ScrollBars = ScrollBars.Vertical
    };
    private readonly Channel<string> logEntries = Channel.CreateBounded<string>(
        new BoundedChannelOptions(256) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    private readonly System.Windows.Forms.Timer logTimer = new() { Interval = 200 };
    private CancellationTokenSource? session;
    private bool closeRequested;

    public ServerForm()
    {
        Text = "局域网鼠标 · Windows 服务端";
        AutoScaleMode = AutoScaleMode.Font;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(560, 420);
        MinimumSize = new Size(420, 350);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(12)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddRow(layout, "TCP 端口", port);
        AddRow(layout, "电脑 IPv4", addresses);
        AddRow(layout, "配对码", pairingCode);
        AddWideRow(layout, bluetooth, SizeType.AutoSize);

        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top };
        buttons.Controls.Add(toggle);
        status.Margin = new Padding(8, 7, 0, 0);
        buttons.Controls.Add(status);
        AddWideRow(layout, buttons, SizeType.AutoSize);
        AddWideRow(layout, new Label
        {
            AutoSize = true,
            Text = "IP 连接未加密，仅限可信局域网；蓝牙请先在系统中配对。"
        }, SizeType.AutoSize);
        AddWideRow(layout, new Label { AutoSize = true, Text = "连接日志" }, SizeType.AutoSize);
        AddWideRow(layout, log, SizeType.Percent);
        Controls.Add(layout);

        toggle.Click += async (_, _) =>
        {
            if (session is { } current)
                StopServer(current);
            else
                await RunServerAsync();
        };
        logTimer.Tick += (_, _) => FlushLog();
        logTimer.Start();
    }

    private async Task RunServerAsync()
    {
        using var current = new CancellationTokenSource();
        session = current;
        int selectedPort = (int)port.Value;
        bool enableBluetooth = bluetooth.Checked;
        string token = ServerInfo.CreatePairingCode();
        status.Text = "正在启动…";
        toggle.Text = "停止服务";
        port.Enabled = bluetooth.Enabled = false;
        try
        {
            await Task.Run(async () =>
            {
                string ips = string.Join(Environment.NewLine, ServerInfo.GetLocalAddresses());
                var server = new MouseServer(IPAddress.Any, selectedPort, token, new WindowsMouseInput(), WriteLog);
                await server.RunAsync(() => BeginInvoke(() =>
                {
                    if (session != current || current.IsCancellationRequested)
                        return;
                    addresses.Text = ips.Length == 0 ? "未找到局域网 IPv4 地址" : ips;
                    pairingCode.Text = token;
                    status.Text = "运行中";
                    WriteLog($"服务已启动，监听 TCP {selectedPort}。");
                }), current.Token, enableBluetooth);
            });
            status.Text = "已停止";
            WriteLog("服务已停止。");
        }
        catch (Exception ex) when (ex is SocketException or IOException or NetworkInformationException)
        {
            status.Text = "服务出错";
            WriteLog($"服务错误：{ex.Message}");
        }
        finally
        {
            session = null;
            pairingCode.Clear();
            addresses.Clear();
            port.Enabled = bluetooth.Enabled = toggle.Enabled = true;
            toggle.Text = "启动服务";
            FlushLog();
            if (closeRequested)
                Close();
        }
    }

    private void StopServer(CancellationTokenSource current)
    {
        toggle.Enabled = false;
        status.Text = "正在停止…";
        current.Cancel();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (!e.Cancel && session is { } current)
        {
            e.Cancel = true;
            closeRequested = true;
            StopServer(current);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            logTimer.Dispose();
        base.Dispose(disposing);
    }

    private void WriteLog(string message) =>
        logEntries.Writer.TryWrite($"{DateTime.Now:HH:mm:ss}  {message}");

    private void FlushLog()
    {
        var batch = new StringBuilder();
        while (logEntries.Reader.TryRead(out string? entry))
            batch.AppendLine(entry);
        if (batch.Length == 0)
            return;
        log.AppendText(batch.ToString());
        if (log.TextLength > LogLimit)
        {
            log.Select(0, log.TextLength - LogLimit);
            log.SelectedText = string.Empty;
            log.Select(log.TextLength, 0);
        }
        log.ScrollToCaret();
    }

    private static void AddRow(TableLayoutPanel layout, string label, Control field)
    {
        int row = layout.RowCount++;
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
        field.Dock = DockStyle.Top;
        layout.Controls.Add(field, 1, row);
    }

    private static void AddWideRow(TableLayoutPanel layout, Control control, SizeType size)
    {
        int row = layout.RowCount++;
        layout.RowStyles.Add(new RowStyle(size, size == SizeType.Percent ? 100 : 0));
        layout.Controls.Add(control, 0, row);
        layout.SetColumnSpan(control, 2);
    }
}
