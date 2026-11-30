using System;
using System.ComponentModel.Design;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using Microsoft.VisualStudio.CommandBars;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using EnvDTE;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.TextManager.Interop;
using VSCurrentFile;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Workspace.VSIntegration.Contracts;
using Task = System.Threading.Tasks.Task;
using Process = System.Diagnostics.Process;

[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]
namespace CLearn
{
    [Guid(PackageId)]
    [PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
    [ProvideMenuResource("Menus.ctmenu", 5)]
    [ProvideOptionPage(typeof(CurrentFileOptions), "VS Current File", "General", 0, 0, true)]
    public sealed class CurrentFilePackage : AsyncPackage, IOleCommandTarget
    {
        public const string PackageId = "a36efc52-bacd-4bd5-adc2-68a95dd5e0aa";
        private static readonly Guid Commands = new Guid("d9487cc5-8f34-4b13-af4e-4d17fdf9c981");
        private DTE dte;
        private IVsRegisterPriorityCommandTarget router;
        private IVsOutputWindowPane output;
        private OleMenuCommandService menus;
        private ErrorListProvider errors;
        private uint cookie;
        private bool busy, doctorBusy, disposed, toolbarAttempted;
        private DTEEvents startupEvents;
        private readonly string root = Store.DefaultRoot;
        private string Helper => Path.Combine(Path.GetDirectoryName(GetType().Assembly.Location), "VSCurrentFile.Build.exe");
        internal static CurrentFilePackage Instance { get; private set; }

        protected override async Task InitializeAsync(CancellationToken token, IProgress<ServiceProgressData> progress)
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(token);
            Instance = this;
            dte = (DTE)await GetServiceAsync(typeof(DTE));
            var windows = (IVsOutputWindow)await GetServiceAsync(typeof(SVsOutputWindow));
            Guid pane = new Guid("8b56b47f-957d-4642-881c-323df7bcb270");
            windows.CreatePane(ref pane, "VS Current File", 1, 0); windows.GetPane(ref pane, out output);
            errors = new ErrorListProvider(this) {
                ProviderGuid = new Guid("64c98123-dd98-4dfe-ad19-44e4fdf76981"), ProviderName = "VS Current File",
                MaintainInitialTaskOrder = true
            };
            router = (IVsRegisterPriorityCommandTarget)await GetServiceAsync(typeof(SVsRegisterPriorityCommandTarget));
            ErrorHandler.ThrowOnFailure(router.RegisterPriorityCommandTarget(0, this, out cookie));
            var menu = menus = (OleMenuCommandService)await GetServiceAsync(typeof(IMenuCommandService));
            var toggle = new OleMenuCommand((s, e) => ToggleMode(), new CommandID(Commands, 0x0100));
            toggle.BeforeQueryStatus += (s, e) => {
                try { bool current = LoadSettings().CurrentFile(Workspace()); toggle.Text = "VS Current File: " + (current ? "当前文件模式（点击切回项目）" : "原生项目模式（点击运行当前文件）"); toggle.Checked = current; toggle.Enabled = !busy && dte.Debugger.CurrentMode == dbgDebugMode.dbgDesignMode; }
                catch { toggle.Enabled = false; }
            };
            menu.AddCommand(toggle);
            menu.AddCommand(new OleMenuCommand((s, e) => ShowOptionPage(typeof(CurrentFileOptions)), new CommandID(Commands, 0x0101)));
            var doctor = new OleMenuCommand((s, e) => {
                if (doctorBusy) return;
                doctorBusy = true;
                _ = JoinableTaskFactory.RunAsync(CheckEnvironmentAsync);
            }, new CommandID(Commands, 0x0102));
            doctor.BeforeQueryStatus += (s, e) => doctor.Enabled = !doctorBusy;
            menu.AddCommand(doctor);
            AddLaunchCommand(menu, 0x0110, true);
            AddLaunchCommand(menu, 0x0111, false);
            InitializeToolbar();
            // Preserve existing launch bindings. Only copy a legacy restore backup when one is discovered.
            TryCopyLegacyBackup(dte.ActiveDocument?.FullName);
            _ = JoinableTaskFactory.RunAsync(() => SweepAsync(false));
            Write("VS Current File " + Store.Version + " loaded. F5: debug active .c/.cpp; Ctrl+F5: run. Tools menu switches project mode.\n");
        }

        private void AddLaunchCommand(OleMenuCommandService menu, int id, bool debug)
        {
            var command = new OleMenuCommand((s, e) => StartCurrentFile(debug), new CommandID(Commands, id));
            command.BeforeQueryStatus += (s, e) => command.Enabled = CanLaunchCurrentFile();
            menu.AddCommand(command);
        }
        private void InitializeToolbar()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                using (var registry = UserRegistryRoot)
                using (var state = registry.OpenSubKey(@"VSCurrentFile\UI"))
                    if (Equals(state?.GetValue("ToolbarInitializedV1"), 1)) return;
                var shell = (IVsShell)GetService(typeof(SVsShell));
                object initializing;
                if (shell != null && ErrorHandler.Succeeded(shell.GetProperty((int)__VSSPROPID.VSSPROPID_Zombie, out initializing)) && Equals(initializing, true))
                {
                    startupEvents = dte.Events.DTEEvents;
                    startupEvents.OnStartupComplete += OnStartupComplete;
                    return;
                }
                ShowToolbarOnce();
            }
            catch (Exception ex) { Write("[Toolbar] Open View > Toolbars > VS Current File to show the toolbar. " + ex.Message + "\n"); }
        }
        private void OnStartupComplete()
        {
            StopWaitingForToolbar();
            ShowToolbarOnce();
        }
        private void StopWaitingForToolbar()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (startupEvents == null) return;
            startupEvents.OnStartupComplete -= OnStartupComplete;
            startupEvents = null;
        }
        private void ShowToolbarOnce()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (disposed || toolbarAttempted) return;
            toolbarAttempted = true;
            try
            {
                using (var registry = UserRegistryRoot)
                using (var state = registry.CreateSubKey(@"VSCurrentFile\UI"))
                {
                    if (Equals(state.GetValue("ToolbarInitializedV1"), 1)) return;
                    var bars = (CommandBars)dte.CommandBars;
                    bars["VS Current File"].Visible = true;
                    state.SetValue("ToolbarInitializedV1", 1, RegistryValueKind.DWord);
                }
            }
            catch (Exception ex) { Write("[Toolbar] Open View > Toolbars > VS Current File to show the toolbar. " + ex.Message + "\n"); }
        }
        internal void ToggleMode()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (busy || dte.Debugger.CurrentMode != dbgDebugMode.dbgDesignMode) return;
            try
            {
                string workspace = Workspace();
                var saved = SettingsStore.Update(root, latest => {
                    string value = latest.CurrentFile(workspace) ? "NativeProject" : "CurrentFile";
                    if (workspace == null) latest.Defaults.Mode = value;
                    else {
                        string key = UserSettings.Key(workspace); SettingsValues local;
                        if (!latest.WorkspaceOverrides.TryGetValue(key, out local)) latest.WorkspaceOverrides[key] = local = new SettingsValues();
                        local.Mode = value;
                    }
                });
                Write("[Mode] " + saved.Resolve(workspace).Mode + " / " + (workspace ?? "standalone documents") + "\n");
            }
            catch (Exception ex) { Write("[Settings] " + ex.Message + "\n"); }
        }
        private UserSettings LoadSettings()
        {
            var settings = UserSettings.Load(root);
            if (!string.IsNullOrEmpty(settings.Warning)) Write("[Settings] " + settings.Warning + "\n");
            return settings;
        }
        internal string CurrentWorkspace => Workspace();
        internal bool CurrentMode => LoadSettings().CurrentFile(Workspace());
        internal void ClearCache()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (busy) { Write("Build in progress; cache cleanup skipped.\n"); return; }
            JoinableTaskFactory.RunAsync(() => SweepAsync(true));
        }
        private async Task SweepAsync(bool clearAll)
        {
            try {
                int count = await Task.Run(() => Cleanup.Sweep(root, clearAll));
                if (clearAll) Write("[Cache] Cleaned " + count + " completed runs; active and prepared runs retained.\n");
            }
            catch (Exception ex) { Write("[Cache] Cleanup could not finish: " + ex.Message + "\n"); }
        }
        private string Workspace()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            // In Open Folder, VS exposes the folder through Solution.FullName on supported shells.
            try
            {
                string solution = dte.Solution?.FullName;
                if (!string.IsNullOrWhiteSpace(solution)) return Path.GetFullPath(solution).TrimEnd('\\');
                var component = (IComponentModel)GetService(typeof(SComponentModel));
                var folders = component?.GetService<IVsFolderWorkspaceService>();
                return folders?.CurrentWorkspace?.Location;
            }
            catch { return null; }
        }
        private static bool NativeFile(Document doc)
        {
            return doc != null && CanStartCurrentFile(doc.FullName, true, false, false);
        }
        internal static bool CanStartCurrentFile(string source, bool isDesignMode, bool isBusy, bool isDisposed)
        {
            if (isDisposed || isBusy || !isDesignMode || string.IsNullOrWhiteSpace(source)) return false;
            string extension = Path.GetExtension(source);
            return extension.Equals(".c", StringComparison.OrdinalIgnoreCase) || extension.Equals(".cpp", StringComparison.OrdinalIgnoreCase);
        }
        private bool CanLaunchCurrentFile()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (disposed || busy) return false;
            try { return CanStartCurrentFile(dte?.ActiveDocument?.FullName, dte != null && dte.Debugger.CurrentMode == dbgDebugMode.dbgDesignMode, busy, disposed); }
            catch { return false; }
        }
        private void RefreshCommandState()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (disposed) return;
            try { ((IVsUIShell)GetService(typeof(SVsUIShell)))?.UpdateCommandUI(0); }
            catch (COMException) { }
            catch (InvalidOperationException) { }
        }
        private bool Handles(ref Guid group, uint id)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (disposed || dte == null || group != VSConstants.GUID_VSStandardCommandSet97 || !IsStart(id)) return false;
            try { return dte.Debugger.CurrentMode == dbgDebugMode.dbgDesignMode && NativeFile(dte.ActiveDocument) && LoadSettings().CurrentFile(Workspace()); }
            catch (Exception ex) { Write("[Settings] " + ex.Message + "\n"); return false; }
        }
        private static bool IsStart(uint id) => id == (uint)VSConstants.VSStd97CmdID.Start || id == (uint)VSConstants.VSStd97CmdID.StartNoDebug;
        public int QueryStatus(ref Guid group, uint count, OLECMD[] commands, IntPtr text)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (group == Commands && menus != null) return ((IOleCommandTarget)menus).QueryStatus(ref group, count, commands, text);
            if (count == 0 || !Handles(ref group, commands[0].cmdID)) return (int)Microsoft.VisualStudio.OLE.Interop.Constants.OLECMDERR_E_NOTSUPPORTED;
            for (int i = 0; i < count; i++) if (IsStart(commands[i].cmdID)) commands[i].cmdf = (uint)OLECMDF.OLECMDF_SUPPORTED | (busy ? 0u : (uint)OLECMDF.OLECMDF_ENABLED);
            return VSConstants.S_OK;
        }
        public int Exec(ref Guid group, uint id, uint options, IntPtr input, IntPtr result)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (group == Commands && menus != null) return ((IOleCommandTarget)menus).Exec(ref group, id, options, input, result);
            if (!Handles(ref group, id)) return (int)Microsoft.VisualStudio.OLE.Interop.Constants.OLECMDERR_E_NOTSUPPORTED;
            StartCurrentFile(id == (uint)VSConstants.VSStd97CmdID.Start);
            return VSConstants.S_OK;
        }
        private void StartCurrentFile(bool debug)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (disposed || busy) return;
            try
            {
                Document document = dte?.ActiveDocument;
                string source = document?.FullName;
                if (!CanStartCurrentFile(source, dte != null && dte.Debugger.CurrentMode == dbgDebugMode.dbgDesignMode, busy, disposed)) return;
                // Capture the document, workspace and resolved settings before any await.
                string workspace = Workspace();
                var settings = LoadSettings().Resolve(workspace);
                busy = true;
                RefreshCommandState();
                _ = JoinableTaskFactory.RunAsync(() => BuildAndLaunchAsync(source, document, debug, settings, workspace));
            }
            catch (Exception ex) { busy = false; RefreshCommandState(); Write("[VS Current File] " + ex.Message + "\n"); }
        }
        private void Write(string text) => output?.OutputStringThreadSafe(text);
        private async Task BuildAndLaunchAsync(string source, Document document, bool debug, SettingsValues settings, string workspace)
        {
            try
            {
                await JoinableTaskFactory.SwitchToMainThreadAsync(); output.Activate();
                errors.Tasks.Clear();
                if (!document.Saved)
                {
                    // Use the editor save contract so read-only/Save As prompts remain
                    // interactive; DTE automation saves can fail without offering Cancel.
                    var persistence = new RunningDocumentTable(this).FindDocument(source) as IVsPersistDocData;
                    if (persistence == null) throw new InvalidOperationException("The captured document cannot be saved.");
                    string savedPath; int cancelled;
                    int saved = persistence.SaveDocData(VSSAVEFLAGS.VSSAVE_Save, out savedPath, out cancelled);
                    if (cancelled != 0) throw new OperationCanceledException("Save cancelled; nothing launched.");
                    ErrorHandler.ThrowOnFailure(saved);
                    if (!document.Saved) throw new OperationCanceledException("Save cancelled; nothing launched.");
                    source = document.FullName; // Save As may change the captured document's path.
                }
                if (!File.Exists(source)) throw new InvalidOperationException("Save the active file before running it.");
                string workingDirectory = settings.ResolveWorkingDirectory(source, workspace);
                TryCopyLegacyBackup(source);
                string vsRoot = Directory.GetParent(Directory.GetParent(dte.FullName).FullName).Parent.FullName;
                string request = Path.Combine(root, "Requests", Guid.NewGuid().ToString("N") + ".json");
                Directory.CreateDirectory(Path.GetDirectoryName(request));
                Write("\n[Current file] " + source + "\n[Mode] " + (debug ? "Debug" : "Run") + " / " + settings.Configuration + "\n");
                Store.Audit(root, new { phase = "build", source, debug, configuration = settings.Configuration, utc = DateTime.UtcNow });
                var arguments = new List<string> { "build", "--source", source, "--configuration", settings.Configuration, "--vs", vsRoot, "--result", request, "--c-standard", settings.CStandard, "--cpp-standard", settings.CppStandard, "--working-directory", workingDirectory };
                foreach (string directory in CompilerOptions.ParseLines(settings.IncludeDirectories)) { arguments.Add("--include"); arguments.Add(directory); }
                foreach (string definition in CompilerOptions.ParseLines(settings.PreprocessorDefinitions)) { arguments.Add("--define"); arguments.Add(definition); }
                int code = await Task.Run(() => RunHelper(arguments.ToArray(), true));
                await JoinableTaskFactory.SwitchToMainThreadAsync();
                if (disposed) return;
                if (!File.Exists(request)) throw new InvalidOperationException("Build failed without a result; no previous executable was started. See VS Current File output.");
                var built = Store.Read<BuildResult>(request);
                if (built == null || !string.Equals(built.source, source, StringComparison.OrdinalIgnoreCase) || built.configuration != settings.Configuration) throw new InvalidOperationException("Build result does not match the captured source.");
                ShowDiagnostics(built.diagnostics, built.diagnosticSummary);
                if (built.timings != null) Write("[Timing] environment " + Milliseconds(built.timings.environmentMs) + " ms; compile " + Milliseconds(built.timings.compileMs) + " ms; link " + Milliseconds(built.timings.linkMs) + " ms; total " + Milliseconds(built.timings.totalMs) + " ms.\n");
                if (code != 0 || !built.success) throw new InvalidOperationException("Build failed; no previous executable was started. See VS Current File output and Error List.");
                if (!File.Exists(built.executable) || !string.Equals(built.workingDirectory, workingDirectory, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Build result does not match the captured source or working directory.");
                Store.Within(built.executable, Path.Combine(root, "Cache"));
                if (dte.Debugger.CurrentMode != dbgDebugMode.dbgDesignMode) throw new InvalidOperationException("Another debug session started; launch cancelled.");
                var debugger = (IVsDebugger4)await GetServiceAsync(typeof(SVsShellDebugger));
                var targets = new[] { new VsDebugTargetInfo4 {
                    dlo = (uint)DEBUG_LAUNCH_OPERATION.DLO_CreateProcess,
                    bstrExe = built.executable, bstrCurDir = built.workingDirectory, bstrArg = settings.Arguments,
                    guidLaunchDebugEngine = VSConstants.DebugEnginesGuids.NativeOnly_guid,
                    LaunchFlags = (uint)__VSDBGLAUNCHFLAGS158.DBGLAUNCH_IntegratedConsole | (debug ? 0u : (uint)__VSDBGLAUNCHFLAGS.DBGLAUNCH_NoDebug),
                    fSendToOutputWindow = false
                }};
                var processes = new VsDebugTargetProcessInfo[1]; debugger.LaunchDebugTargets4(1, targets, processes);
                int pid = checked((int)processes[0].dwProcessId);
                long created = ((long)(uint)processes[0].creationTime.dwHighDateTime << 32) | (uint)processes[0].creationTime.dwLowDateTime;
                if (pid > 0)
                {
                    // Independent watcher survives closing VS; each unique run has its own locked manifest.
                    StartWatcher(built.manifest, pid, created, settings.DeleteExeOnExit.Value);
                }
                else Write("[Cleanup] VS returned no target PID; executable retained for safe manual cache cleanup.\n");
                Store.Audit(root, new { phase = "launched", source, debug, executable = built.executable, workingDirectory = built.workingDirectory, processId = pid, creationTime = created, utc = DateTime.UtcNow });
                Write("[Launched] " + built.executable + "\n[Working directory] " + built.workingDirectory + "\n");
            }
            catch (Exception ex)
            {
                await JoinableTaskFactory.SwitchToMainThreadAsync(); Write("[VS Current File] " + ex.Message + "\n");
                Store.Audit(root, new { phase = "blocked", source, debug, message = ex.Message, utc = DateTime.UtcNow });
            }
            finally { await JoinableTaskFactory.SwitchToMainThreadAsync(); busy = false; if (!disposed) RefreshCommandState(); }
        }
        private static string Milliseconds(double value) => value.ToString("0.0", CultureInfo.InvariantCulture);
        internal static ErrorTask CreateDiagnosticTask(BuildDiagnostic diagnostic)
        {
            if (diagnostic == null) throw new ArgumentNullException(nameof(diagnostic));
            return new ErrorTask {
                Category = TaskCategory.BuildCompile,
                ErrorCategory = diagnostic.severity == "warning" ? TaskErrorCategory.Warning : diagnostic.severity == "message" ? TaskErrorCategory.Message : TaskErrorCategory.Error,
                Text = (string.IsNullOrEmpty(diagnostic.code) ? "" : diagnostic.code + ": ") + diagnostic.message,
                Document = diagnostic.file ?? "", Line = diagnostic.line > 0 ? diagnostic.line - 1 : -1,
                Column = diagnostic.column > 0 ? diagnostic.column - 1 : -1
            };
        }
        private void ShowDiagnostics(List<BuildDiagnostic> diagnostics, string summary)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (errors == null || diagnostics == null) return;
            foreach (var diagnostic in diagnostics)
            {
                if (diagnostic == null) continue;
                var task = CreateDiagnosticTask(diagnostic);
                if (!string.IsNullOrEmpty(diagnostic.file) && diagnostic.line > 0) task.Navigate += NavigateDiagnostic;
                errors.Tasks.Add(task);
            }
            if (!string.IsNullOrEmpty(summary)) errors.Tasks.Add(CreateDiagnosticTask(new BuildDiagnostic { severity = "message", code = "VSCF_DIAGNOSTICS", message = summary }));
            if (errors.Tasks.Count > 0) errors.Show();
        }
        private void NavigateDiagnostic(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var task = sender as ErrorTask;
            if (disposed || task == null || string.IsNullOrEmpty(task.Document)) return;
            try {
                IVsUIHierarchy hierarchy; uint item; IVsWindowFrame frame; IVsTextView view;
                // Use the native editor view directly. Task rows and IVsTextView coordinates are zero-based.
                VsShellUtilities.OpenDocument(this, task.Document, VSConstants.LOGVIEWID_Code, out hierarchy, out item, out frame, out view);
                if (frame != null) ErrorHandler.ThrowOnFailure(frame.Show());
                if (view != null && task.Line >= 0) {
                    ErrorHandler.ThrowOnFailure(view.SetCaretPos(task.Line, Math.Max(0, task.Column)));
                    ErrorHandler.ThrowOnFailure(view.CenterLines(task.Line, 1));
                }
            }
            catch (Exception ex) { Write("[Navigation] " + ex.Message + "\n"); }
        }
        private async Task CheckEnvironmentAsync()
        {
            try {
                await JoinableTaskFactory.SwitchToMainThreadAsync();
                output.Activate();
                string vsRoot = Directory.GetParent(Directory.GetParent(dte.FullName).FullName).Parent.FullName;
                string request = Path.Combine(root, "Requests", Guid.NewGuid().ToString("N") + ".json");
                Directory.CreateDirectory(Path.GetDirectoryName(request));
                Write("\n[Environment check] Checking the registered VS installation, MSVC x64 and Windows SDK.\n");
                int code = await Task.Run(() => RunHelper(new[] { "doctor", "--vs", vsRoot, "--result", request }, true));
                await JoinableTaskFactory.SwitchToMainThreadAsync();
                if (disposed) return;
                if (!File.Exists(request)) throw new InvalidOperationException("Environment check returned no report. See the helper output above.");
                var report = Store.Read<HealthReport>(request);
                if (report == null) throw new InvalidOperationException("Environment check returned an unreadable report.");
                Write("[Environment] " + (report.success && code == 0 ? "Ready" : "Needs attention") + " / VS Current File " + report.version + " / compiler " + (report.compilerVersion ?? "unavailable") + "\n");
                if (report.checks != null) foreach (var check in report.checks) {
                    if (check != null) Write("[" + (check.success ? "OK" : "Action") + "] " + check.code + ": " + check.message + "\n");
                }
            }
            catch (Exception ex) { await JoinableTaskFactory.SwitchToMainThreadAsync(); if (!disposed) Write("[Environment check] " + ex.Message + "\n"); }
            finally { await JoinableTaskFactory.SwitchToMainThreadAsync(); doctorBusy = false; }
        }
        private int RunHelper(string[] args, bool capture)
        {
            var start = new ProcessStartInfo(Helper, string.Join(" ", args.Select(Store.Quote))) { UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = capture, RedirectStandardError = capture, WorkingDirectory = Path.GetDirectoryName(Helper) };
            if (capture) { start.StandardOutputEncoding = Store.Utf8; start.StandardErrorEncoding = Store.Utf8; }
            using (var p = new Process { StartInfo = start })
            {
                if (capture) { p.OutputDataReceived += (s, e) => { if (e.Data != null) Write(e.Data + "\n"); }; p.ErrorDataReceived += (s, e) => { if (e.Data != null) Write(e.Data + "\n"); }; }
                p.Start(); if (capture) { p.BeginOutputReadLine(); p.BeginErrorReadLine(); } p.WaitForExit(); return p.ExitCode;
            }
        }
        private void StartWatcher(string manifest, int pid, long created, bool delete)
        {
            string[] args = { "watch", "--manifest", manifest, "--pid", pid.ToString(), "--created", created.ToString(), "--delete", delete.ToString() };
            using (var process = Process.Start(new ProcessStartInfo(Helper, string.Join(" ", args.Select(Store.Quote))) { UseShellExecute = false, CreateNoWindow = true })) { }
        }
        private void TryCopyLegacyBackup(string source)
        {
            try
            {
                if (string.IsNullOrEmpty(source)) return;
                string destination = Path.Combine(root, "Backups", "legacy-keybindings-before.json");
                if (File.Exists(destination)) return;
                for (var dir = new FileInfo(source).Directory; dir != null; dir = dir.Parent)
                {
                    string backup = Path.Combine(dir.FullName, "out", "current-file", "keybindings-before.json");
                    if (!File.Exists(backup)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)); File.Copy(backup, destination, false); break;
                }
            }
            catch (IOException) { }
        }
        protected override void Dispose(bool disposing)
        {
            disposed = true; if (Instance == this) Instance = null;
            if (disposing && ThreadHelper.CheckAccess()) StopWaitingForToolbar();
            if (disposing) { errors?.Dispose(); errors = null; }
            if (disposing && cookie != 0 && ThreadHelper.CheckAccess()) router?.UnregisterPriorityCommandTarget(cookie);
            base.Dispose(disposing);
        }
    }
}
