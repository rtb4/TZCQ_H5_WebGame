namespace WebGame.Server;

/// <summary>选择在线角色进行发物和通知，操作仍经过正常业务事务。</summary>
internal sealed class FormRoleTools : Form
{
    private readonly ServerEngine engine;
    private readonly ComboBox roleList = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly NumericUpDown itemId = new() { Minimum = 1, Maximum = int.MaxValue, Value = 280310, Dock = DockStyle.Fill };
    // 元宝按long累计，这里放到int上限；道具发放仍单独限制单次数量，避免一次写入百万堆叠。
    private readonly NumericUpDown count = new() { Minimum = 1, Maximum = int.MaxValue, Value = 1, Dock = DockStyle.Fill };
    private readonly TextBox message = new() { MaxLength = 200, Dock = DockStyle.Fill };
    private readonly Label result = new() { AutoSize = true, Dock = DockStyle.Fill, MaximumSize = new Size(580, 0) };
    private readonly FlowLayoutPanel commands = new() { AutoSize = true, Dock = DockStyle.Fill };
    private bool busy;
    private Guid? grantRequest;
    private (long Actor, int Item, int Count)? grantArguments;
    private Guid? currencyRequest;
    private (long Actor, int Count)? currencyArguments;

    /// <summary>建立管理窗口，不连接数据库，不直接触碰在线角色对象。</summary>
    /// <param name="engine">运行中服务。</param>
    public FormRoleTools(ServerEngine engine)
    {
        this.engine = engine;
        Text = "在线角色工具";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(620, 280);
        MinimumSize = new Size(520, 300);
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 7, Padding = new Padding(12), AutoSize = true
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddField(layout, 0, "在线角色", roleList);
        AddField(layout, 1, "物品编号", itemId);
        AddField(layout, 2, "数量", count);
        AddField(layout, 3, "通知正文", message);
        var refresh = new Button { Text = "刷新角色", AutoSize = true };
        var grant = new Button { Text = "发放道具", AutoSize = true };
        var grantCurrency = new Button { Text = "发放元宝", AutoSize = true };
        var personal = new Button { Text = "个人提示", AutoSize = true };
        var broadcast = new Button { Text = "全服通知", AutoSize = true };
        refresh.Click += Refresh_Click;
        grant.Click += Grant_Click;
        grantCurrency.Click += GrantCurrency_Click;
        personal.Click += Personal_Click;
        broadcast.Click += Broadcast_Click;
        commands.Controls.AddRange([refresh, grant, grantCurrency, personal, broadcast]);
        layout.Controls.Add(commands, 0, 4);
        layout.SetColumnSpan(commands, 2);
        layout.Controls.Add(result, 0, 5);
        layout.SetColumnSpan(result, 2);
        Controls.Add(layout);
        FormClosing += ClosingTools;
        RefreshRoles();
    }

    /// <summary>添加一行标准输入及标签。</summary>
    /// <param name="layout">表格布局。</param><param name="row">行。</param>
    /// <param name="name">字段名。</param><param name="control">输入控件。</param>
    private static void AddField(TableLayoutPanel layout, int row, string name, Control control)
    {
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(new Label { Text = name, AutoSize = true, Margin = new Padding(3, 7, 12, 8) }, 0, row);
        layout.Controls.Add(control, 1, row);
    }

    /// <summary>刷新独立在线快照，并尽量保留当前角色选择。</summary>
    private void RefreshRoles()
    {
        long selected = (roleList.SelectedItem as RoleChoice)?.Role.ActorId ?? 0;
        RoleInfo[] roles = engine.GetOnlineRoles();
        roleList.DisplayMember = nameof(RoleInfo.Name);
        // WinForms绑定公开字段时DisplayMember支持有限，直接使用包装显示项。
        roleList.Items.Clear();
        foreach (RoleInfo role in roles) roleList.Items.Add(new RoleChoice(role));
        roleList.DisplayMember = nameof(RoleChoice.Label);
        roleList.SelectedIndex = Array.FindIndex(roles, role => role.ActorId == selected);
        if (roleList.SelectedIndex < 0 && roles.Length > 0) roleList.SelectedIndex = 0;
    }

    /// <summary>刷新按钮只读取缓存快照。</summary>
    /// <param name="sender">按钮。</param><param name="e">点击参数。</param>
    private void Refresh_Click(object? sender, EventArgs e) => RefreshRoles();

    /// <summary>复用稳定操作号发物；失败重试相同参数不重复发奖。</summary>
    /// <param name="sender">按钮。</param><param name="e">点击参数。</param>
    private async void Grant_Click(object? sender, EventArgs e)
    {
        await ExecuteAsync(async () =>
        {
            long actor = SelectedActor();
            var arguments = (actor, (int)itemId.Value, (int)count.Value);
            // 元宝不设单次上限；道具仍按单次10万保护背包与同步包大小。
            if (arguments.Item3 > 100000)
                throw new GameplayException("单次发放道具不能超过100000，请分次发放。");
            if (grantArguments != arguments || grantRequest is null)
            {
                grantArguments = arguments;
                grantRequest = Guid.NewGuid();
            }
            await engine.GrantItemAsync(actor, arguments.Item2, arguments.Item3, grantRequest.Value);
            // 确认成功后的下一次点击才视为新的管理动作。
            grantRequest = null;
            result.Text = "道具已保存并发放。";
        });
    }

    /// <summary>复用稳定操作号发放元宝；失败重试相同参数不重复发奖。</summary>
    /// <param name="sender">按钮。</param><param name="e">点击参数。</param>
    private async void GrantCurrency_Click(object? sender, EventArgs e)
    {
        await ExecuteAsync(async () =>
        {
            long actor = SelectedActor();
            (long Actor, int Count) arguments = (actor, (int)count.Value);
            if (currencyArguments != arguments || currencyRequest is null)
            {
                currencyArguments = arguments;
                currencyRequest = Guid.NewGuid();
            }
            await engine.GrantCurrencyAsync(actor, 1, arguments.Count, currencyRequest.Value);
            currencyRequest = null;
            result.Text = $"元宝已保存并发放：{arguments.Count}。";
        });
    }

    /// <summary>给选择的在线角色发送个人提示。</summary>
    /// <param name="sender">按钮。</param><param name="e">点击参数。</param>
    private async void Personal_Click(object? sender, EventArgs e) =>
        await ExecuteAsync(async () => { await engine.SendAdminNoticeAsync(SelectedActor(), message.Text); result.Text = "个人提示已发送。"; });

    /// <summary>向全部在线角色发送公告。</summary>
    /// <param name="sender">按钮。</param><param name="e">点击参数。</param>
    private async void Broadcast_Click(object? sender, EventArgs e) =>
        await ExecuteAsync(async () => { await engine.SendAdminNoticeAsync(0, message.Text); result.Text = "全服通知已发送。"; });

    /// <summary>拒绝未选择角色的管理动作。</summary>
    /// <returns>选中角色标识。</returns>
    private long SelectedActor() => (roleList.SelectedItem as RoleChoice)?.Role.ActorId
        ?? throw new GameplayException("请选择在线角色。");

    /// <summary>串行执行管理动作，显示可观察结果，异常不越过窗体事件边界。</summary>
    /// <param name="action">异步业务。</param><returns>业务和控件恢复完成。</returns>
    private async Task ExecuteAsync(Func<Task> action)
    {
        if (busy) return;
        busy = true;
        commands.Enabled = false;
        roleList.Enabled = itemId.Enabled = count.Enabled = message.Enabled = false;
        try { await action(); }
        catch (Exception ex) { result.Text = "操作未完成：" + ex.Message; }
        finally
        {
            busy = false;
            commands.Enabled = true;
            roleList.Enabled = itemId.Enabled = count.Enabled = message.Enabled = true;
        }
    }

    /// <summary>在途事务必须先返回，关闭窗口不能遗失管理结果。</summary>
    /// <param name="sender">管理窗体。</param><param name="e">关闭参数。</param>
    private void ClosingTools(object? sender, FormClosingEventArgs e)
    {
        if (busy)
        {
            e.Cancel = true;
            result.Text = "正在等待管理操作完成。";
        }
    }

    /// <summary>只向ComboBox暴露显示文字和独立角色快照。</summary>
    private sealed record RoleChoice(RoleInfo Role)
    {
        public string Label => $"{Role.Name}  [ID {Role.ActorId} / Lv{Role.Level}]";
    }
}
