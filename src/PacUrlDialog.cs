using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ClaudePacProxy
{
    /// <summary>
    /// “编辑脚本地址”窗口：编辑 PAC 脚本地址，并勾选保存到 Claude、Windows 代理设置或两者
    /// </summary>
    /// <remarks>
    /// @author Yukun Bo
    /// @date 2026/11/20
    /// </remarks>
    public class PacUrlDialog : Form
    {
        /// <summary>
        /// 设计时的屏幕 DPI（100% 缩放）
        /// </summary>
        private const float DesignDpi = 96f;

        /// <summary>
        /// 内容区宽度（100% 缩放下的像素）
        /// </summary>
        private const int ContentWidth = 560;

        /// <summary>
        /// 窗口内边距（100% 缩放下的像素）
        /// </summary>
        private const int WindowPadding = 14;

        /// <summary>
        /// 控件之间的垂直间距（100% 缩放下的像素）
        /// </summary>
        private const int RowSpacing = 8;

        /// <summary>
        /// 状态提示区的最小高度（100% 缩放下的像素，约两行文字）
        /// </summary>
        private const int StatusMinHeight = 44;

        /// <summary>
        /// 按钮最小宽度（100% 缩放下的像素）
        /// </summary>
        private const int ButtonMinWidth = 88;

        /// <summary>
        /// 按钮最小高度（100% 缩放下的像素）
        /// </summary>
        private const int ButtonMinHeight = 32;

        /// <summary>
        /// 保存目标下方“当前地址”说明的左缩进（100% 缩放下的像素，与勾选框文字对齐）
        /// </summary>
        private const int TargetDetailIndent = 20;

        /// <summary>
        /// 当前屏幕相对 100% 缩放的倍数
        /// </summary>
        private readonly float dpiScale;

        /// <summary>
        /// 地址输入框（可直接输入，也可从下拉的地址记录中选择）
        /// </summary>
        private readonly ComboBox urlComboBox;

        /// <summary>
        /// 本次在窗口中从记录里删除的地址
        /// </summary>
        private readonly List<string> removedUrls = new List<string>();

        /// <summary>
        /// 状态提示
        /// </summary>
        private readonly Label statusLabel;

        /// <summary>
        /// 测试按钮
        /// </summary>
        private readonly Button testButton;

        /// <summary>
        /// 保存按钮（两个保存目标都没勾选时不可点）
        /// </summary>
        private readonly Button saveButton;

        /// <summary>
        /// 勾选框：保存到 Claude
        /// </summary>
        private readonly CheckBox claudeCheckBox;

        /// <summary>
        /// 勾选框：保存到 Windows 代理设置
        /// </summary>
        private readonly CheckBox windowsCheckBox;

        /// <summary>
        /// 构造窗口
        /// </summary>
        /// <param name="options">打开参数：预填地址、下拉记录、提示、两个保存目标的当前地址与默认勾选</param>
        public PacUrlDialog(PacUrlDialogOptions options)
        {
            Text = "编辑脚本地址";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            // 字体按磅设置，会随系统缩放自动放大；像素尺寸由 ScaleBy 按 DPI 换算，不再依赖自动缩放
            AutoScaleMode = AutoScaleMode.None;
            // 界面字体与对话框字号
            Font = new Font(AppConstants.UiFontName, AppConstants.DialogFontSize);
            using (Graphics graphics = CreateGraphics())
            {
                // 设计时的屏幕 DPI
                dpiScale = graphics.DpiX / DesignDpi;
            }
            // 窗口大小随内容自动调整
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            // 窗口内边距
            Padding = new Padding(ScaleBy(WindowPadding));
            // 内容区宽度
            int contentWidth = ScaleBy(ContentWidth);

            Label tipLabel = new Label();
            tipLabel.Text = "PAC 脚本地址（点右侧箭头可选择用过的地址）";
            tipLabel.AutoSize = true;
            tipLabel.MaximumSize = new Size(contentWidth, 0);
            tipLabel.Margin = BottomMargin();

            urlComboBox = new ComboBox();
            // 可输入的下拉框：既能直接输入新地址，也能从记录中选择
            urlComboBox.DropDownStyle = ComboBoxStyle.DropDown;
            urlComboBox.Width = contentWidth;
            urlComboBox.Margin = BottomMargin();
            if (options.History != null)
            {
                foreach (string url in options.History)
                {
                    urlComboBox.Items.Add(url);
                }
            }
            urlComboBox.Text = options.InitialUrl ?? string.Empty;

            Label saveToLabel = new Label();
            saveToLabel.Text = "保存到：";
            saveToLabel.AutoSize = true;
            saveToLabel.Margin = new Padding(0);

            claudeCheckBox = CreateTargetCheckBox("Claude", options.SaveToClaude);
            string claudeDetail = DescribeCurrentUrl(options.ClaudeCurrentUrl, "未设置");
            if (options.ClaudeFollowsWindows)
            {
                claudeDetail += "（Claude 现在跟随 Windows，切换到“固定脚本地址”后才使用这个地址）";
            }
            Label claudeDetailLabel = CreateTargetDetail(claudeDetail, contentWidth);

            windowsCheckBox = CreateTargetCheckBox("Windows 代理设置（与“设置”页面的“脚本地址”是同一项）", options.SaveToWindows || options.WindowsRequired);
            string windowsDetail = DescribeCurrentUrl(options.WindowsCurrentUrl, "未填写");
            if (options.WindowsRequired)
            {
                // 打开“使用设置脚本”必须有地址，此项不可取消
                windowsCheckBox.Enabled = false;
                windowsDetail += "（保存后同时打开“使用设置脚本”）";
            }
            Label windowsDetailLabel = CreateTargetDetail(windowsDetail, contentWidth);

            statusLabel = new Label();
            statusLabel.AutoSize = true;
            // 文字超过内容区宽度时自动换行，至少保留两行的高度
            statusLabel.MaximumSize = new Size(contentWidth, 0);
            statusLabel.MinimumSize = new Size(contentWidth, ScaleBy(StatusMinHeight));
            statusLabel.Margin = BottomMargin();
            statusLabel.Text = options.Hint ?? string.Empty;

            testButton = CreateButton("测试");
            testButton.Click += OnTestClick;
            Button removeButton = CreateButton("删除此记录");
            removeButton.Click += OnRemoveClick;
            saveButton = CreateButton("保存");
            saveButton.Click += OnSaveClick;
            claudeCheckBox.CheckedChanged += OnTargetCheckedChanged;
            windowsCheckBox.CheckedChanged += OnTargetCheckedChanged;
            UpdateSaveButtonState();
            Button cancelButton = CreateButton("取消");
            cancelButton.DialogResult = DialogResult.Cancel;

            AcceptButton = saveButton;
            CancelButton = cancelButton;

            TableLayoutPanel layout = new TableLayoutPanel();
            layout.AutoSize = true;
            layout.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            layout.ColumnCount = 1;
            layout.Controls.Add(tipLabel);
            layout.Controls.Add(urlComboBox);
            layout.Controls.Add(saveToLabel);
            layout.Controls.Add(claudeCheckBox);
            layout.Controls.Add(claudeDetailLabel);
            layout.Controls.Add(windowsCheckBox);
            layout.Controls.Add(windowsDetailLabel);
            layout.Controls.Add(statusLabel);
            layout.Controls.Add(CreateButtonRow(contentWidth, new Control[] { testButton, removeButton }, new Control[] { saveButton, cancelButton }));
            Controls.Add(layout);
        }

        /// <summary>
        /// 按当前屏幕缩放比例换算像素
        /// </summary>
        private int ScaleBy(int value)
        {
            return (int)Math.Round(value * dpiScale);
        }

        /// <summary>
        /// 只在下方留出间距的外边距
        /// </summary>
        private Padding BottomMargin()
        {
            // 控件之间的垂直间距
            return new Padding(0, 0, 0, ScaleBy(RowSpacing));
        }

        /// <summary>
        /// 生成保存目标的“当前地址”说明；地址为空时显示给定的文字
        /// </summary>
        private static string DescribeCurrentUrl(string url, string emptyText)
        {
            return "当前：" + (string.IsNullOrWhiteSpace(url) ? emptyText : url.Trim());
        }

        /// <summary>
        /// 创建保存目标的勾选框
        /// </summary>
        private CheckBox CreateTargetCheckBox(string text, bool isChecked)
        {
            CheckBox checkBox = new CheckBox();
            checkBox.Text = text;
            checkBox.Checked = isChecked;
            checkBox.AutoSize = true;
            // 控件之间的垂直间距（勾选框上方留一半）
            checkBox.Margin = new Padding(0, ScaleBy(RowSpacing) / 2, 0, 0);
            return checkBox;
        }

        /// <summary>
        /// 创建保存目标下方的说明（灰色、缩进、超出宽度自动换行）
        /// </summary>
        private Label CreateTargetDetail(string text, int contentWidth)
        {
            Label label = new Label();
            label.Text = text;
            label.AutoSize = true;
            label.ForeColor = SystemColors.GrayText;
            // 说明文字的左缩进，与勾选框文字对齐
            int indent = ScaleBy(TargetDetailIndent);
            label.MaximumSize = new Size(contentWidth - indent, 0);
            // 控件之间的垂直间距（说明下方留一半）
            label.Margin = new Padding(indent, 0, 0, ScaleBy(RowSpacing) / 2);
            return label;
        }

        /// <summary>
        /// 勾选变化时刷新保存按钮是否可点
        /// </summary>
        private void OnTargetCheckedChanged(object sender, EventArgs e)
        {
            UpdateSaveButtonState();
        }

        /// <summary>
        /// 至少勾选一个保存目标时才能保存
        /// </summary>
        private void UpdateSaveButtonState()
        {
            saveButton.Enabled = claudeCheckBox.Checked || windowsCheckBox.Checked;
        }

        /// <summary>
        /// 创建按钮行：左侧一组按钮靠左，右侧一组按钮靠右
        /// </summary>
        private Control CreateButtonRow(int width, Control[] leftButtons, Control[] rightButtons)
        {
            TableLayoutPanel row = new TableLayoutPanel();
            row.AutoSize = true;
            row.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            row.ColumnCount = 2;
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            row.MinimumSize = new Size(width, 0);
            row.Margin = new Padding(0);

            FlowLayoutPanel left = CreateButtonGroup(leftButtons);
            left.Anchor = AnchorStyles.Left;
            FlowLayoutPanel right = CreateButtonGroup(rightButtons);
            right.Anchor = AnchorStyles.Right;
            row.Controls.Add(left, 0, 0);
            row.Controls.Add(right, 1, 0);
            return row;
        }

        /// <summary>
        /// 创建横向排列的一组按钮
        /// </summary>
        private static FlowLayoutPanel CreateButtonGroup(Control[] buttons)
        {
            FlowLayoutPanel group = new FlowLayoutPanel();
            group.AutoSize = true;
            group.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            group.FlowDirection = FlowDirection.LeftToRight;
            group.WrapContents = false;
            group.Margin = new Padding(0);
            group.Controls.AddRange(buttons);
            return group;
        }

        /// <summary>
        /// 输入框中的地址
        /// </summary>
        public string PacUrl
        {
            get { return urlComboBox.Text.Trim(); }
        }

        /// <summary>
        /// 是否保存到 Claude
        /// </summary>
        public bool SaveToClaude
        {
            get { return claudeCheckBox.Checked; }
        }

        /// <summary>
        /// 是否保存到 Windows 代理设置
        /// </summary>
        public bool SaveToWindows
        {
            get { return windowsCheckBox.Checked; }
        }

        /// <summary>
        /// 本次在窗口中从记录里删除的地址（无论保存还是取消，删除都应生效）
        /// </summary>
        public IList<string> RemovedUrls
        {
            get { return removedUrls.AsReadOnly(); }
        }

        /// <summary>
        /// 创建按钮：宽度随文字自动撑开，不小于最小尺寸
        /// </summary>
        private Button CreateButton(string text)
        {
            Button button = new Button();
            button.Text = text;
            button.AutoSize = true;
            button.AutoSizeMode = AutoSizeMode.GrowOnly;
            // 按钮最小宽度与最小高度
            button.MinimumSize = new Size(ScaleBy(ButtonMinWidth), ScaleBy(ButtonMinHeight));
            button.Padding = new Padding(ScaleBy(6), 0, ScaleBy(6), 0);
            return button;
        }

        /// <summary>
        /// “删除此记录”：把输入框中的地址从下拉记录里删掉（不影响 Claude 和 Windows 当前使用的地址）
        /// </summary>
        private void OnRemoveClick(object sender, EventArgs e)
        {
            string url = PacUrl;
            int index = FindHistoryIndex(url);
            if (index < 0)
            {
                statusLabel.Text = "输入框中的地址不在记录里，无需删除。";
                return;
            }
            removedUrls.Add((string)urlComboBox.Items[index]);
            urlComboBox.Items.RemoveAt(index);
            // 删除选中项会清空输入框，这里把文字放回去，方便确认删的是哪一条
            urlComboBox.Text = url;
            statusLabel.Text = "已从记录中删除。Claude 和 Windows 当前使用的地址都不受影响。";
        }

        /// <summary>
        /// 在下拉记录中查找地址的位置（忽略大小写），找不到返回 -1
        /// </summary>
        private int FindHistoryIndex(string url)
        {
            for (int i = 0; i < urlComboBox.Items.Count; i++)
            {
                if (AppConfig.IsSamePacUrl((string)urlComboBox.Items[i], url))
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>
        /// “保存”：校验保存目标与地址格式后关闭窗口
        /// </summary>
        private void OnSaveClick(object sender, EventArgs e)
        {
            if (!SaveToClaude && !SaveToWindows)
            {
                statusLabel.Text = "请至少勾选一个保存位置。";
                return;
            }
            if (!IsValidUrl(PacUrl))
            {
                statusLabel.Text = "地址格式不正确，需要以 http:// 或 https:// 开头。";
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        }

        /// <summary>
        /// “测试”：直连下载一次，检查地址能否访问、内容是否为 PAC
        /// </summary>
        private async void OnTestClick(object sender, EventArgs e)
        {
            string url = PacUrl;
            if (!IsValidUrl(url))
            {
                statusLabel.Text = "地址格式不正确，需要以 http:// 或 https:// 开头。";
                return;
            }
            testButton.Enabled = false;
            statusLabel.Text = "正在测试……";
            string result = await Task.Run(() => TestDownload(url));
            statusLabel.Text = result;
            testButton.Enabled = true;
        }

        /// <summary>
        /// 判断地址是否为 http/https 绝对地址
        /// </summary>
        private static bool IsValidUrl(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri))
            {
                return false;
            }
            return uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps;
        }

        /// <summary>
        /// 直连下载 PAC 并返回测试结论
        /// </summary>
        private static string TestDownload(string url)
        {
            try
            {
                int statusCode;
                // 测试时直连，不经过任何代理
                byte[] content = PacDownloader.Download(url, out statusCode);
                string body = PacDownloader.DecodeText(content);
                string summary = "可以访问：HTTP " + statusCode + "，" + body.Length + " 个字符";
                if (PacDownloader.LooksLikePac(content))
                {
                    return summary + "，内容是有效的 PAC 脚本。";
                }
                return summary + "，但内容中没有 FindProxyForURL，可能不是 PAC 脚本。";
            }
            catch (Exception ex)
            {
                AppLogger.Error("测试 PAC 地址失败：" + url, ex);
                return "无法访问：" + ex.Message;
            }
        }
    }
}
