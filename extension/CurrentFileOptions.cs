using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.VisualStudio.Shell;
using VSCurrentFile;

namespace CLearn
{
    [Guid("702d2e5a-71a5-4ef0-86e8-2f689f5be161")]
    public sealed class CurrentFileOptions : DialogPage
    {
        private OptionsControl control;
        protected override IWin32Window Window => control ?? (control = new OptionsControl());
        protected override void OnActivate(System.ComponentModel.CancelEventArgs e) { base.OnActivate(e); control?.Reload(); }
        protected override void OnApply(PageApplyEventArgs e) { control?.Save(); base.OnApply(e); }
    }
    internal sealed class OptionsControl : UserControl
    {
        private readonly ComboBox configuration = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
        private readonly CheckBox delete = new CheckBox { Text = "退出后删除 exe（保留缓存）", AutoSize = true };
        private readonly CheckBox current = new CheckBox { Text = "新工作区默认：当前文件模式", AutoSize = true };
        private readonly Label mode = new Label { AutoSize = true };
        public OptionsControl()
        {
            var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(12), AutoScroll = true };
            configuration.Items.AddRange(new object[] { "Debug", "Release" });
            var toggle = new Button { Text = "切换当前工作区模式", AutoSize = true };
            toggle.Click += (s, e) => { CurrentFilePackage.Instance?.ToggleMode(); Reload(); };
            var clear = new Button { Text = "清理已完成运行的缓存", AutoSize = true };
            clear.Click += (s, e) => CurrentFilePackage.Instance?.ClearCache();
            layout.Controls.Add(new Label { Text = "独立编译配置（x64）", AutoSize = true }); layout.Controls.Add(configuration);
            layout.Controls.Add(delete); layout.Controls.Add(current); layout.Controls.Add(mode); layout.Controls.Add(toggle); layout.Controls.Add(clear);
            layout.Controls.Add(new Label { Text = "F5 调试，Ctrl+F5 运行。\n多源码和第三方库使用原生项目模式。\n缓存位于用户目录。", AutoSize = true });
            Controls.Add(layout); Size = new Size(560, 300); Reload();
        }
        internal void Reload()
        {
            try { var settings = UserSettings.Load(Store.DefaultRoot); configuration.SelectedItem = settings.Configuration; delete.Checked = settings.DeleteExeOnExit; current.Checked = settings.DefaultCurrentFile;
                mode.Text = "当前工作区：" + (CurrentFilePackage.Instance?.CurrentMode == true ? "当前文件模式" : "原生项目模式"); }
            catch (Exception ex) { mode.Text = ex.Message; }
        }
        internal void Save()
        {
            var settings = UserSettings.Load(Store.DefaultRoot); settings.Configuration = (string)configuration.SelectedItem ?? "Debug";
            settings.DeleteExeOnExit = delete.Checked; settings.DefaultCurrentFile = current.Checked; settings.Save(Store.DefaultRoot);
        }
    }
}
