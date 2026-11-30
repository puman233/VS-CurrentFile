using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;
using VSCurrentFile;

namespace CLearn
{
    [Guid("702d2e5a-71a5-4ef0-86e8-2f689f5be161")]
    public sealed class CurrentFileOptions : DialogPage
    {
        private OptionsControl control;
        protected override IWin32Window Window {
            get { if (control == null) control = new OptionsControl(); control.BeginSession(); return control; }
        }
        protected override void OnActivate(CancelEventArgs e) { base.OnActivate(e); control?.BeginSession(); }
        protected override void OnApply(PageApplyEventArgs e) {
            if (control != null && !control.TryApply()) { e.ApplyBehavior = ApplyKind.CancelNoNavigate; return; }
            base.OnApply(e);
        }
        protected override void OnClosed(EventArgs e) { control?.EndSession(); base.OnClosed(e); }
    }

    internal sealed class OptionsControl : UserControl
    {
        private sealed class Row {
            public PropertyInfo Field;
            public CheckBox Inherit;
            public Control Editor;
            public Label Effective;
            public Label Error;
        }
        private readonly ComboBox scope = Combo(new[] { "全局默认" });
        private readonly Label workspace = Label("绑定工作区");
        private readonly Label status = Label("设置状态");
        private readonly Dictionary<string, Row> rows = new Dictionary<string, Row>();
        private readonly ComboBox mode = Combo(new[] { "当前文件模式", "原生项目模式" });
        private readonly ComboBox configuration = Combo(new[] { "Debug", "Release" });
        private readonly ComboBox cStandard = Combo(new[] { "C11", "C17" });
        private readonly ComboBox cppStandard = Combo(new[] { "C++14", "C++17", "C++20" });
        private readonly Func<SettingsSession> sessionFactory;
        private readonly TextBox includeDirectories = Lines("头文件目录");
        private readonly TextBox preprocessorDefinitions = Lines("预处理器宏");
        private readonly TextBox arguments = new TextBox { Width = 350, AccessibleName = "程序启动参数" };
        private readonly ComboBox directoryKind = Combo(new[] { "源码目录", "工作区目录（无工作区时使用源码目录）", "自定义目录" });
        private readonly TextBox directoryPath = new TextBox { Width = 300, AccessibleName = "自定义工作目录绝对路径" };
        private readonly Button browse = new Button { Text = "浏览(&B)...", AutoSize = true };
        private readonly ComboBox delete = Combo(new[] { "开启", "关闭" });
        private readonly Button reset = new Button { Text = "恢复全局默认(&R)", AutoSize = true };
        private readonly Button clear = new Button { Text = "立即清理已完成缓存(&C)", AutoSize = true };
        private SettingsSession session;
        private bool rendering, editingWorkspace;
        private static Label Label(string text) => new Label { Text = text, AutoSize = true, MaximumSize = new Size(600, 0), AccessibleName = text };
        private static ComboBox Combo(string[] values) {
            var result = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
            result.Items.AddRange(values); result.SelectedIndex = 0; return result;
        }
        private sealed class MultilineTextBox : TextBox
        {
            protected override CreateParams CreateParams {
                get {
                    var parameters = base.CreateParams;
                    // Native property-page hosts query edit-control styles before WinForms key preprocessing.
                    if (Multiline && AcceptsReturn) parameters.Style |= 0x1000; // ES_WANTRETURN
                    return parameters;
                }
            }
            protected override void WndProc(ref Message message) {
                base.WndProc(ref message);
                // TextBoxBase removes WANTALLKEYS when AcceptsTab is false; restore it for Return only.
                if (message.Msg == 0x0087 && message.WParam.ToInt64() == (int)Keys.Return && Multiline && AcceptsReturn)
                    message.Result = new IntPtr(message.Result.ToInt64() | 0x0004); // WM_GETDLGCODE / DLGC_WANTMESSAGE
            }
        }
        private static TextBox Lines(string name) => new MultilineTextBox {
            Width = 450, Height = 72, Multiline = true, AcceptsReturn = true,
            ScrollBars = ScrollBars.Vertical, AccessibleName = name
        };
        public OptionsControl() : this(() => new SettingsSession(Store.DefaultRoot, CurrentFilePackage.Instance?.CurrentWorkspace)) { }
        internal OptionsControl(Func<SettingsSession> sessionFactory)
        {
            this.sessionFactory = sessionFactory ?? throw new ArgumentNullException(nameof(sessionFactory));
            AutoScaleMode = AutoScaleMode.Dpi; AutoScroll = true; Font = SystemFonts.MessageBoxFont;
            Size = new Size(680, 620); MinimumSize = new Size(460, 350);
            var layout = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Padding = new Padding(12) };
            Controls.Add(layout); layout.Controls.Add(Label("编辑范围(&S)")); layout.Controls.Add(scope); layout.Controls.Add(workspace);
            layout.Controls.Add(Label("设置在下一次启动时生效；原生项目模式使用项目自己的构建与启动配置。"));
            var modes = Group(layout, "运行模式"); AddRow(modes, "Mode", "运行模式", mode);
            var build = Group(layout, "编译（固定 x64、UTF-8）");
            AddRow(build, "Configuration", "构建配置", configuration); AddRow(build, "CStandard", "C 语言标准", cStandard); AddRow(build, "CppStandard", "C++ 语言标准", cppStandard);
            AddRow(build, "IncludeDirectories", "头文件目录（每行一个）", includeDirectories);
            build.Controls.Add(Label("相对目录按当前源码所在目录解析；每行一个路径，不额外加引号。空列表可覆盖全局目录。"));
            AddRow(build, "PreprocessorDefinitions", "预处理器宏（每行一个）", preprocessorDefinitions);
            build.Controls.Add(Label("每行一个 NAME 或 NAME=value，不额外加引号。空列表可覆盖全局宏；不支持任意编译参数。"));
            var launch = Group(layout, "程序启动"); AddRow(launch, "Arguments", "启动参数", arguments);
            var directory = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            directory.Controls.Add(directoryKind);
            var paths = new FlowLayoutPanel { AutoSize = true, WrapContents = false }; paths.Controls.Add(directoryPath); paths.Controls.Add(browse); directory.Controls.Add(paths);
            AddRow(launch, "WorkingDirectory", "工作目录", directory);
            launch.Controls.Add(Label("参数示例：--name \"中文 空格\"。空参数可以覆盖全局值；自定义目录必须存在。"));
            AddRow(Group(layout, "退出清理"), "DeleteExeOnExit", "退出后删除 exe（保留 obj/pdb）", delete);
            var apply = new Button { Text = "应用(&A)", AutoSize = true };
            apply.Click += (s, e) => TryApply();
            var actions = new FlowLayoutPanel { AutoSize = true }; actions.Controls.Add(apply); actions.Controls.Add(reset); actions.Controls.Add(clear); layout.Controls.Add(actions);
            layout.Controls.Add(Label("恢复默认／继承需点击“应用”或“确定”保存。缓存清理立即执行，不随“取消”撤销。")); layout.Controls.Add(status);
            scope.SelectedIndexChanged += (s, e) => { if (!rendering && session != null) { CaptureDraft(); editingWorkspace = scope.SelectedIndex == 1; Render(); } };
            foreach (var editor in new[] { mode, configuration, cStandard, cppStandard, directoryKind, delete }) editor.SelectedIndexChanged += Edited;
            arguments.TextChanged += Edited; directoryPath.TextChanged += Edited;
            includeDirectories.TextChanged += Edited; preprocessorDefinitions.TextChanged += Edited;
            browse.Click += (s, e) => {
                using (var dialog = new FolderBrowserDialog { Description = "选择程序启动时的工作目录", ShowNewFolderButton = false }) {
                    if (Directory.Exists(directoryPath.Text)) dialog.SelectedPath = directoryPath.Text;
                    if (dialog.ShowDialog(this) == DialogResult.OK) directoryPath.Text = dialog.SelectedPath;
                }
            };
            reset.Click += (s, e) => {
                if (session == null) return;
                if (editingWorkspace) session.ResetWorkspace(); else session.ResetGlobal();
                Render(); status.Text = "已修改草稿；点击“应用”保存，或“取消”放弃。";
            };
            clear.Click += (s, e) => {
                try { CurrentFilePackage.Instance?.ClearCache(); status.Text = "缓存清理已请求；结果请查看 VS Current File 输出窗格。未保存设置不会因此应用。"; }
                catch { status.Text = "缓存清理未完成，请查看输出窗格并重试。"; }
            };
            VSColorTheme.ThemeChanged += ThemeChanged; ApplyTheme();
        }
        private static FlowLayoutPanel Group(TableLayoutPanel parent, string title) {
            var group = new GroupBox { Text = title, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(10), Margin = new Padding(0, 10, 0, 0), Dock = DockStyle.Top };
            var body = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Dock = DockStyle.Fill, Padding = new Padding(0, 8, 0, 0) };
            group.Controls.Add(body); parent.Controls.Add(group); return body;
        }
        private void AddRow(FlowLayoutPanel group, string name, string label, Control editor) {
            var body = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, 3, 0, 6) };
            body.Controls.Add(Label(label));
            var inherit = new CheckBox { Text = "继承全局", AutoSize = true, AccessibleName = label + "：继承全局" };
            body.Controls.Add(inherit); editor.AccessibleName = label; body.Controls.Add(editor);
            var effective = Label(label + "有效值"); body.Controls.Add(effective);
            var error = Label(""); error.Visible = false; error.AccessibleName = label + "错误"; body.Controls.Add(error); group.Controls.Add(body);
            rows.Add(name, new Row { Field = typeof(SettingsValues).GetProperty(name), Inherit = inherit, Editor = editor, Effective = effective, Error = error });
            inherit.CheckedChanged += (s, e) => { if (!rendering) { CaptureDraft(); Render(); status.Text = "尚未应用。"; } };
        }
        public void BeginSession() {
            if (session != null) return;
            try {
                session = sessionFactory();
                if (session == null) throw new InvalidOperationException("设置会话工厂未返回会话。");
                rendering = true; scope.Items.Clear(); scope.Items.Add("全局默认"); if (session.Workspace != null) scope.Items.Add("当前工作区");
                scope.SelectedIndex = 0; editingWorkspace = false; rendering = false;
                workspace.Text = session.Workspace == null ? "独立文档：使用全局设置。" : "绑定工作区：" + session.Workspace;
                Render(); status.Text = session.Warning ?? "修改后点击“应用”；本页不会修改项目文件。";
            }
            catch (Exception ex) {
                rendering = false; session = null; status.Text = "无法读取设置：" + ex.Message + " 关闭此页，排除问题后重新打开；原文件未被覆盖。";
                foreach (var row in rows.Values) { row.Editor.Enabled = false; row.Inherit.Enabled = false; }
                scope.Enabled = reset.Enabled = false;
            }
        }
        public void EndSession() { session = null; }
        private void Edited(object sender, EventArgs e) {
            if (rendering || session == null) return;
            ClearErrors(); CaptureDraft(); UpdateDirectoryEnabled(); UpdateEffective(); status.Text = "尚未应用；修改仅影响下一次启动。";
        }
        private SettingsValues ReadEditors() => new SettingsValues {
            Mode = mode.SelectedIndex == 0 ? "CurrentFile" : "NativeProject", Configuration = (string)configuration.SelectedItem,
            CStandard = cStandard.SelectedIndex == 0 ? "c11" : "c17",
            CppStandard = new[] { "c++14", "c++17", "c++20" }[Math.Max(0, cppStandard.SelectedIndex)], Arguments = arguments.Text,
            IncludeDirectories = includeDirectories.Text, PreprocessorDefinitions = preprocessorDefinitions.Text,
            WorkingDirectory = new DirectorySettings { Kind = new[] { "Source", "Workspace", "Custom" }[Math.Max(0, directoryKind.SelectedIndex)], CustomPath = directoryPath.Text },
            DeleteExeOnExit = delete.SelectedIndex == 0
        };
        private void CaptureDraft() {
            if (session == null || rendering) return;
            var values = ReadEditors(); var target = editingWorkspace ? session.Local() : session.Draft.Defaults;
            foreach (var row in rows.Values) row.Field.SetValue(target, editingWorkspace && row.Inherit.Checked ? null : row.Field.GetValue(values, null), null);
        }
        private void Render() {
            if (session == null) return;
            rendering = true; ClearErrors();
            var values = session.Draft.Resolve(editingWorkspace ? session.Workspace : null);
            var local = editingWorkspace ? session.Local() : session.Draft.Defaults;
            mode.SelectedIndex = values.Mode == "CurrentFile" ? 0 : 1; configuration.SelectedItem = values.Configuration;
            cStandard.SelectedIndex = values.CStandard == "c11" ? 0 : 1; cppStandard.SelectedIndex = Array.IndexOf(new[] { "c++14", "c++17", "c++20" }, values.CppStandard);
            includeDirectories.Text = values.IncludeDirectories; preprocessorDefinitions.Text = values.PreprocessorDefinitions;
            arguments.Text = values.Arguments; directoryKind.SelectedIndex = Array.IndexOf(new[] { "Source", "Workspace", "Custom" }, values.WorkingDirectory.Kind);
            directoryPath.Text = values.WorkingDirectory.CustomPath ?? ""; delete.SelectedIndex = values.DeleteExeOnExit.Value ? 0 : 1;
            foreach (var row in rows.Values) {
                row.Inherit.Enabled = true; row.Inherit.Visible = editingWorkspace; row.Inherit.Checked = editingWorkspace && row.Field.GetValue(local, null) == null;
                row.Editor.Enabled = !row.Inherit.Checked;
            }
            scope.Enabled = reset.Enabled = true; clear.Enabled = CurrentFilePackage.Instance != null;
            reset.Text = editingWorkspace ? "恢复工作区继承(&R)" : "恢复全局默认(&R)";
            UpdateDirectoryEnabled(); UpdateEffective(); rendering = false;
        }
        private void UpdateDirectoryEnabled() {
            bool enabled = rows["WorkingDirectory"].Editor.Enabled && directoryKind.SelectedIndex == 2;
            directoryPath.Enabled = browse.Enabled = enabled;
        }
        private void UpdateEffective() {
            if (session == null) return;
            var value = session.Draft.Resolve(editingWorkspace ? session.Workspace : null);
            rows["Mode"].Effective.Text = "有效值：" + (value.Mode == "CurrentFile" ? "当前文件模式" : "原生项目模式");
            rows["Configuration"].Effective.Text = "有效值：" + value.Configuration;
            rows["CStandard"].Effective.Text = "有效值：" + value.CStandard.ToUpperInvariant(); rows["CppStandard"].Effective.Text = "有效值：" + value.CppStandard.ToUpperInvariant();
            rows["IncludeDirectories"].Effective.Text = EffectiveLines(value.IncludeDirectories, "目录");
            rows["PreprocessorDefinitions"].Effective.Text = EffectiveLines(value.PreprocessorDefinitions, "宏");
            rows["Arguments"].Effective.Text = value.Arguments.Length == 0 ? "有效值：空参数" : "有效值：使用上方参数文本（不会写入启动日志）";
            rows["WorkingDirectory"].Effective.Text = "有效值：" + (value.WorkingDirectory.Kind == "Custom" ? value.WorkingDirectory.CustomPath : value.WorkingDirectory.Kind == "Source" ? "源码目录" : "工作区目录；独立文档使用源码目录");
            rows["DeleteExeOnExit"].Effective.Text = "有效值：" + (value.DeleteExeOnExit.Value ? "开启" : "关闭");
        }
        private static string EffectiveLines(string value, string kind) {
            try {
                string[] lines = CompilerOptions.ParseLines(value);
                return lines.Length == 0 ? "有效值：无额外" + kind : "有效值：" + lines.Length + " 项；" + string.Join("；", lines);
            }
            catch (ArgumentException ex) { return "当前草稿格式无效：" + ex.Message; }
        }
        private void ClearErrors() { foreach (var row in rows.Values) { row.Error.Text = ""; row.Error.Visible = false; } }
        public bool TryApply() {
            if (session == null) return false;
            try { ClearErrors(); CaptureDraft(); session.Apply(); Render(); status.Text = "已应用，下次启动生效。"; return true; }
            catch (SettingsValidationException ex) {
                if (ex.WorkspaceScope != editingWorkspace && session.Workspace != null) scope.SelectedIndex = ex.WorkspaceScope ? 1 : 0;
                status.Text = "未保存：" + ex.Message;
                Row row; if (rows.TryGetValue(ex.Field, out row)) {
                    row.Error.Text = "未保存：" + ex.Message; row.Error.Visible = true;
                    Control target = !row.Editor.Enabled ? (Control)row.Inherit : ex.Field == "WorkingDirectory" ? directoryPath : row.Editor;
                    ScrollControlIntoView(target); target.Focus();
                }
                return false;
            }
            catch (Exception ex) { status.Text = "未保存：" + ex.Message + " 输入已保留，可重试。"; return false; }
        }
        private void ThemeChanged(ThemeChangedEventArgs args) {
            if (IsDisposed) return;
            if (IsHandleCreated && InvokeRequired) { BeginInvoke((MethodInvoker)ApplyTheme); return; } ApplyTheme();
        }
        private void ApplyTheme() {
            Color background = SystemColors.Window, foreground = SystemColors.WindowText;
            try { if (!SystemInformation.HighContrast) { background = VSColorTheme.GetThemedColor(EnvironmentColors.ToolWindowBackgroundColorKey); foreground = VSColorTheme.GetThemedColor(EnvironmentColors.ToolWindowTextColorKey); } }
            catch { /* The designer has no VS theme service. */ }
            PaintControls(this, background, foreground);
        }
        private static void PaintControls(Control parent, Color background, Color foreground) {
            parent.BackColor = background; parent.ForeColor = foreground;
            foreach (Control child in parent.Controls) PaintControls(child, background, foreground);
        }
        protected override void OnVisibleChanged(EventArgs e) {
            base.OnVisibleChanged(e);
            // DialogPage reparents the native control after its first layout. Repaint all
            // child HWNDs once the final host size is available, including on reopening.
            if (Visible && IsHandleCreated) BeginInvoke((MethodInvoker)(() => {
                if (IsDisposed || !Visible) return;
                ResizeEditors(); PerformLayout(); Refresh();
            }));
        }
        protected override void OnResize(EventArgs e) {
            base.OnResize(e); ResizeEditors();
        }
        private void ResizeEditors() {
            if (rows.Count == 0) return;
            int width = Math.Max(240, ClientSize.Width - 80);
            ResizeLabels(this, width);
            foreach (var combo in new[] { scope, mode, configuration, cStandard, cppStandard, directoryKind, delete }) combo.Width = Math.Min(400, width);
            includeDirectories.Width = preprocessorDefinitions.Width = Math.Min(450, width);
            arguments.Width = Math.Min(450, width); directoryPath.Width = Math.Max(120, Math.Min(350, width - browse.Width - 12));
        }
        private static void ResizeLabels(Control parent, int width) {
            foreach (Control child in parent.Controls) { if (child is Label) child.MaximumSize = new Size(width, 0); ResizeLabels(child, width); }
        }
        protected override void Dispose(bool disposing) { if (disposing) VSColorTheme.ThemeChanged -= ThemeChanged; base.Dispose(disposing); }
    }
}
