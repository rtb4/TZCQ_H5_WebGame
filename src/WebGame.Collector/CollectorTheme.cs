namespace WebGame.Collector;

/// <summary>为采集器窗口提供接近 VS Code 的深灰配色，不干预网页内容。</summary>
internal static class CollectorTheme
{
    public static readonly Color Background = Color.FromArgb(30, 30, 30);
    private static readonly Color Panel = Color.FromArgb(37, 37, 38);
    private static readonly Color Toolbar = Color.FromArgb(51, 51, 51);
    private static readonly Color Input = Color.FromArgb(60, 60, 60);
    private static readonly Color Text = Color.FromArgb(204, 204, 204);
    private static readonly Color Border = Color.FromArgb(69, 69, 69);
    private static readonly Color Hover = Color.FromArgb(75, 75, 75);
    private static readonly Color Selection = Color.FromArgb(38, 79, 120);
    private static readonly Color Accent = Color.FromArgb(0, 122, 204);

    /// <summary>为窗口或新标签应用相同配色；高对比度模式保留系统可访问性颜色。</summary>
    /// <param name="control">需要调整的采集器控件树，不包含网页 DOM。</param>
    public static void Apply(Control control)
    {
        if (SystemInformation.HighContrast)
            return;
        control.BackColor = control is Form or TabPage ? Background : Panel;
        control.ForeColor = Text;
        switch (control)
        {
            case TabPage page:
                page.UseVisualStyleBackColor = false;
                break;
            case TextBoxBase textBox:
                textBox.BackColor = textBox.ReadOnly ? Background : Input;
                textBox.BorderStyle = BorderStyle.FixedSingle;
                break;
            case Button button:
                button.UseVisualStyleBackColor = false;
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderColor = Border;
                button.FlatAppearance.MouseOverBackColor = Hover;
                button.FlatAppearance.MouseDownBackColor = Selection;
                break;
            case ToolStrip strip:
                // 自定义渲染器覆盖系统浅色悬停和选中底色，保留原按钮图标及命令。
                strip.BackColor = Toolbar;
                strip.Renderer = new ToolStripProfessionalRenderer(new CollectorColors())
                {
                    RoundedEdges = false
                };
                foreach (ToolStripItem item in strip.Items)
                {
                    item.ForeColor = Text;
                    if (item is ToolStripTextBox address)
                    {
                        address.BackColor = Input;
                        address.TextBox.BackColor = Input;
                        address.TextBox.ForeColor = Text;
                        address.BorderStyle = BorderStyle.FixedSingle;
                    }
                }
                break;
        }
        foreach (Control child in control.Controls)
            Apply(child);
    }

    /// <summary>使用纯色工具栏，避免默认专业渲染器绘制浅色渐变及蓝色外框。</summary>
    private sealed class CollectorColors : ProfessionalColorTable
    {
        /// <summary>禁止系统主题覆盖本地色表。</summary>
        public CollectorColors() => UseSystemColors = false;

        public override Color ToolStripGradientBegin => Toolbar;
        public override Color ToolStripGradientMiddle => Toolbar;
        public override Color ToolStripGradientEnd => Toolbar;
        public override Color ToolStripBorder => Border;
        public override Color ToolStripPanelGradientBegin => Panel;
        public override Color ToolStripPanelGradientEnd => Panel;
        public override Color ToolStripContentPanelGradientBegin => Panel;
        public override Color ToolStripContentPanelGradientEnd => Panel;
        public override Color StatusStripGradientBegin => Panel;
        public override Color StatusStripGradientEnd => Panel;
        public override Color ButtonSelectedGradientBegin => Hover;
        public override Color ButtonSelectedGradientMiddle => Hover;
        public override Color ButtonSelectedGradientEnd => Hover;
        public override Color ButtonSelectedHighlight => Hover;
        public override Color ButtonSelectedBorder => Accent;
        public override Color ButtonPressedGradientBegin => Selection;
        public override Color ButtonPressedGradientMiddle => Selection;
        public override Color ButtonPressedGradientEnd => Selection;
        public override Color ButtonPressedHighlight => Selection;
        public override Color ButtonPressedBorder => Accent;
        public override Color ButtonCheckedGradientBegin => Selection;
        public override Color ButtonCheckedGradientMiddle => Selection;
        public override Color ButtonCheckedGradientEnd => Selection;
        public override Color ButtonCheckedHighlight => Selection;
        public override Color ButtonCheckedHighlightBorder => Accent;
        public override Color SeparatorDark => Border;
        public override Color SeparatorLight => Border;
        public override Color GripDark => Border;
        public override Color GripLight => Border;
    }
}
