using System.ComponentModel;

namespace WebGame.Server;

partial class Form1
{
    private IContainer? components;
    private TabControl tabControl1 = null!;
    private TabPage tabPage1 = null!;
    private TextBox textBox_Msg = null!;
    private Button button_StartService = null!;
    private Button button_SaveRoleCache = null!;
    private Button button_OpenGame = null!;
    private Button button_RebuildResourceTable = null!;
    private Button button_ClearMsg = null!;
    private Button button_RoleTools = null!;
    private CheckBox ShowRecv = null!;
    private CheckBox ShowSend = null!;
    private Label label_ServiceState = null!;
    private Label label_DatabaseState = null!;
    private Label label_ResourceState = null!;
    private Label label_OnlineCount = null!;
    private Label label_CacheSaveTime = null!;
    private Label label_GameUrl = null!;
    private System.Windows.Forms.Timer timer_State = null!;

    /// <summary>
    /// 释放窗口控件与状态计时器，业务服务由关闭事件先行停止。
    /// </summary>
    /// <param name="disposing">是否释放托管资源。</param>
    protected override void Dispose(bool disposing)
    {
        // 关闭事件完成后才释放窗口资源，避免后台业务访问已销毁的控件。
        if (disposing)
        {
            components?.Dispose();
            operationGate.Dispose();
            if (ReferenceEquals(Instance, this))
            {
                Instance = null;
            }
        }
        base.Dispose(disposing);
    }

    /// <summary>
    /// 创建与 JYServer 命名一致的标准 WinForms 管理控件。
    /// </summary>
    private void InitializeComponent()
    {
        // 控件只负责运行管理与日志，不引入旧游戏功能或第三方 UI 依赖。
        components = new Container();
        timer_State = new System.Windows.Forms.Timer(components) { Interval = 1000 };
        tabControl1 = new TabControl { Name = "tabControl1", Dock = DockStyle.Fill };
        tabPage1 = new TabPage { Name = "tabPage1", Text = "运行日志", Padding = new Padding(8) };
        textBox_Msg = new TextBox
        {
            Name = "textBox_Msg",
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Font = new Font("Consolas", 10F),
            BackColor = SystemColors.Window,
            MaxLength = 0
        };
        button_StartService = new Button
        {
            Name = "button_StartService", Text = "启动服务", AutoSize = true, MinimumSize = new Size(104, 32)
        };
        button_SaveRoleCache = new Button
        {
            Name = "button_SaveRoleCache", Text = "保存角色", AutoSize = true, MinimumSize = new Size(104, 32)
        };
        button_OpenGame = new Button
        {
            Name = "button_OpenGame", Text = "打开游戏", AutoSize = true, MinimumSize = new Size(104, 32)
        };
        // 较长操作名称保留足够宽度，并随命令栏自动换行。
        button_RebuildResourceTable = new Button
        {
            Name = "button_RebuildResourceTable", Text = "重新生成资源表", AutoSize = true,
            MinimumSize = new Size(168, 32), Padding = new Padding(8, 0, 8, 0)
        };
        button_ClearMsg = new Button
        {
            Name = "button_ClearMsg", Text = "清空显示", AutoSize = true, MinimumSize = new Size(104, 32)
        };
        button_RoleTools = new Button
        {
            Name = "button_RoleTools", Text = "角色工具", AutoSize = true, MinimumSize = new Size(104, 32)
        };
        ShowRecv = new CheckBox
        {
            Name = "ShowRecv", Text = "ShowRecv", AutoSize = true, Margin = new Padding(16, 10, 8, 3)
        };
        ShowSend = new CheckBox
        {
            Name = "ShowSend", Text = "ShowSend", AutoSize = true, Margin = new Padding(8, 10, 8, 3)
        };
        label_ServiceState = CreateStateLabel("label_ServiceState", "服务：已停止");
        label_DatabaseState = CreateStateLabel("label_DatabaseState", "数据库：未连接");
        label_ResourceState = CreateStateLabel("label_ResourceState", "资源：未加载");
        label_OnlineCount = CreateStateLabel("label_OnlineCount", "在线角色：0");
        label_CacheSaveTime = CreateStateLabel("label_CacheSaveTime", "最近保存：无");
        label_GameUrl = CreateStateLabel("label_GameUrl", "本地入口：尚未启动");

        // 自适应布局保留日志的主要空间，状态文字允许随窗口宽度换行。
        FlowLayoutPanel commands = new()
        {
            Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = Padding.Empty
        };
        commands.Controls.AddRange(new Control[]
        {
            button_StartService, button_SaveRoleCache, button_OpenGame, button_RebuildResourceTable,
            button_ClearMsg, button_RoleTools, ShowRecv, ShowSend
        });
        FlowLayoutPanel states = new()
        {
            Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Padding = new Padding(0, 4, 0, 0)
        };
        states.Controls.AddRange(new Control[]
        {
            label_ServiceState, label_DatabaseState, label_ResourceState, label_OnlineCount, label_CacheSaveTime
        });
        TableLayoutPanel layout = new()
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = Padding.Empty
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(commands, 0, 0);
        layout.Controls.Add(textBox_Msg, 0, 1);
        layout.Controls.Add(states, 0, 2);
        layout.Controls.Add(label_GameUrl, 0, 3);
        tabPage1.Controls.Add(layout);
        tabControl1.TabPages.Add(tabPage1);

        // 订阅标准事件；启动状态完全由 ServerEngine 管理。
        timer_State.Tick += timer_State_Tick;
        button_StartService.Click += button_StartService_Click;
        button_SaveRoleCache.Click += button_SaveRoleCache_Click;
        button_OpenGame.Click += button_OpenGame_Click;
        button_RebuildResourceTable.Click += button_RebuildResourceTable_Click;
        button_ClearMsg.Click += button_ClearMsg_Click;
        button_RoleTools.Click += button_RoleTools_Click;
        ShowRecv.CheckedChanged += ShowPacket_CheckedChanged;
        ShowSend.CheckedChanged += ShowPacket_CheckedChanged;
        Shown += Form1_Shown;
        FormClosing += Form1_FormClosing;
        SuspendLayout();
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        ClientSize = new Size(1100, 650);
        MinimumSize = new Size(900, 500);
        Name = "Form1";
        Text = "WebGame GameServer 1.0";
        StartPosition = FormStartPosition.CenterScreen;
        Controls.Add(tabControl1);
        ResumeLayout(false);
    }

    /// <summary>
    /// 创建供 UIMessage 按名称更新的状态标签。
    /// </summary>
    /// <param name="name">控件名称。</param>
    /// <param name="text">初始文字。</param>
    /// <returns>使用标准边距的自适应标签。</returns>
    private static Label CreateStateLabel(string name, string text)
    {
        return new Label
        {
            Name = name, Text = text, AutoSize = true, Margin = new Padding(3, 6, 18, 6)
        };
    }
}
