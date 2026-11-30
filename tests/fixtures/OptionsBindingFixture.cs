using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using VSCurrentFile;

internal static class OptionsBindingFixture
{
    private static readonly BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly Dictionary<string, List<string>> Assemblies = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
    private static Type controlType;
    private static int assertions;
    private static object Field(object owner, string name) { return owner.GetType().GetField(name, PrivateInstance | BindingFlags.Public).GetValue(owner); }
    private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); assertions++; }
    private static object Call(object owner, string method) { return owner.GetType().GetMethod(method, BindingFlags.Public | PrivateInstance).Invoke(owner, null); }
    private static object Row(object control, string name) { return ((IDictionary)Field(control, "rows"))[name]; }
    private static CheckBox Inherit(object control, string name) { return (CheckBox)Field(Row(control, name), "Inherit"); }
    private static TextBox Editor(object control, string name) { return (TextBox)Field(Row(control, name), "Editor"); }
    private static string Effective(object control, string name) { return ((Label)Field(Row(control, name), "Effective")).Text; }
    private static void Scope(object control, int index) { ((ComboBox)Field(control, "scope")).SelectedIndex = index; }
    private static bool Apply(object control) { return (bool)Call(control, "TryApply"); }
    private static UserControl Create(Func<SettingsSession> factory)
    {
        return (UserControl)controlType.GetConstructor(PrivateInstance, null, new[] { typeof(Func<SettingsSession>) }, null).Invoke(new object[] { factory });
    }
    private static Assembly Resolve(object sender, ResolveEventArgs args)
    {
        var wanted = new AssemblyName(args.Name); List<string> candidates;
        if (!Assemblies.TryGetValue(wanted.Name, out candidates)) return null;
        foreach (string file in candidates)
        {
            try { if (AssemblyName.GetAssemblyName(file).FullName == args.Name) return Assembly.LoadFrom(file); }
            catch (BadImageFormatException) { }
        }
        foreach (string file in candidates) { try { return Assembly.LoadFrom(file); } catch (BadImageFormatException) { } }
        return null;
    }
    private static void Index(string directory)
    {
        foreach (string file in Directory.EnumerateFiles(directory, "*.dll", SearchOption.AllDirectories))
        {
            List<string> candidates; string name = Path.GetFileNameWithoutExtension(file);
            if (!Assemblies.TryGetValue(name, out candidates)) Assemblies[name] = candidates = new List<string>();
            candidates.Add(file);
        }
    }
    [STAThread]
    public static int Main(string[] args)
    {
        try {
            // This host never starts or connects to VS, creates a Form, or shows the control.
            Index(Path.Combine(args[0], "Common7", "IDE", "PublicAssemblies"));
            Index(Path.Combine(args[0], "Common7", "IDE", "PrivateAssemblies"));
            AppDomain.CurrentDomain.AssemblyResolve += Resolve;
            var extension = Assembly.LoadFrom(args[1]);
            controlType = extension.GetType("CLearn.OptionsControl", true);
            var packageType = extension.GetType("CLearn.CurrentFilePackage", true);
            MenuRegistration(packageType);
            CurrentFileEligibility(packageType, Path.GetFullPath(args[2]));
            DiagnosticProjection(packageType, Path.GetFullPath(args[2]));
            Run(Path.GetFullPath(args[2]));
            InvalidDrafts(Path.Combine(Path.GetFullPath(args[2]), "invalid-drafts"));
            NativeKeyboardContract(Path.Combine(Path.GetFullPath(args[2]), "keyboard-contract"));
            Console.WriteLine("PASS: " + assertions + " OptionsControl binding, command eligibility, menu registration and diagnostic projection assertions; no VS instance or visible form.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    private static void MenuRegistration(Type packageType)
    {
        // Read the compiled registration metadata without constructing the package or attribute.
        var registrations = packageType.GetCustomAttributesData().Where(attribute =>
            attribute.AttributeType.FullName == "Microsoft.VisualStudio.Shell.ProvideMenuResourceAttribute").ToArray();
        Assert(registrations.Length == 1, "The compiled package has one menu resource registration");
        var arguments = registrations[0].ConstructorArguments;
        Assert(arguments.Count == 2 && (string)arguments[0].Value == "Menus.ctmenu" && Convert.ToInt32(arguments[1].Value) == 5,
            "The compiled package registers Menus.ctmenu version 5");
    }
    private static void CurrentFileEligibility(Type packageType, string root)
    {
        // Exercise the product predicate directly; no package, DTE object or VS service is created.
        var canStart = packageType.GetMethod("CanStartCurrentFile", BindingFlags.Static | BindingFlags.NonPublic,
            null, new[] { typeof(string), typeof(bool), typeof(bool), typeof(bool) }, null);
        Assert(canStart != null && canStart.IsAssembly && canStart.ReturnType == typeof(bool),
            "The internal command eligibility predicate is available without VS services");
        foreach (string source in new[] { null, "", "   ", "source", "source.h", "source.txt", "source.cs", "source.cc", "source.cxx", "source.cpp.txt" }) {
            Assert(!(bool)canStart.Invoke(null, new object[] { source, true, false, false }),
                "No document or an unsupported source must disable current-file commands");
        }
        var states = new[] {
            new { Design = true, Busy = false, Disposed = false, Expected = true },
            new { Design = true, Busy = true, Disposed = false, Expected = false },
            new { Design = true, Busy = false, Disposed = true, Expected = false },
            new { Design = true, Busy = true, Disposed = true, Expected = false },
            new { Design = false, Busy = false, Disposed = false, Expected = false },
            new { Design = false, Busy = true, Disposed = false, Expected = false },
            new { Design = false, Busy = false, Disposed = true, Expected = false },
            new { Design = false, Busy = true, Disposed = true, Expected = false }
        };
        foreach (string name in new[] { "source.c", "source.cpp", "SOURCE.C", "SOURCE.CPP", "空 格.c", "空 格.CPP" }) {
            foreach (var state in states) {
                bool actual = (bool)canStart.Invoke(null, new object[] { Path.Combine(root, name), state.Design, state.Busy, state.Disposed });
                Assert(actual == state.Expected, "Current-file command eligibility must respect extension, design mode, busy and disposed state");
            }
        }
        // Both debugger Run and Break states are represented by isDesignMode=false in this contract.
        foreach (string debuggerState in new[] { "Run", "Break" }) {
            Assert(!(bool)canStart.Invoke(null, new object[] { Path.Combine(root, "source.cpp"), false, false, false }),
                "Debugger " + debuggerState + " state must disable current-file commands");
        }
    }
    private static object Property(object owner, string name) { return owner.GetType().GetProperty(name).GetValue(owner, null); }
    private static void DiagnosticProjection(Type packageType, string root)
    {
        // Invoke only the pure static projection; no AsyncPackage or provider is constructed.
        string source = Path.Combine(root, "source.cpp"), header = Path.Combine(root, "header.h");
        var project = packageType.GetMethod("CreateDiagnosticTask", BindingFlags.Static | BindingFlags.NonPublic);
        Assert(project != null, "The diagnostic projection is available without VS services");
        var error = project.Invoke(null, new object[] { new BuildDiagnostic {
            severity = "error", code = "C2143", message = "syntax error", file = source, line = 1, column = 1
        } });
        Assert(Property(error, "ErrorCategory").ToString() == "Error" && Property(error, "Category").ToString() == "BuildCompile", "Error severity and build category project correctly");
        Assert((string)Property(error, "Text") == "C2143: syntax error" && (string)Property(error, "Document") == source, "Error code, message and file are preserved");
        Assert((int)Property(error, "Line") == 0 && (int)Property(error, "Column") == 0, "First source location maps from one-based to zero-based");
        var warning = project.Invoke(null, new object[] { new BuildDiagnostic {
            severity = "warning", code = "C4101", message = "unused variable", file = source, line = 27, column = 9
        } });
        Assert(Property(warning, "ErrorCategory").ToString() == "Warning" && Property(warning, "Category").ToString() == "BuildCompile", "Warning severity and build category project correctly");
        Assert((int)Property(warning, "Line") == 26 && (int)Property(warning, "Column") == 8, "Source line and column are each converted exactly once");
        var message = project.Invoke(null, new object[] { new BuildDiagnostic {
            severity = "message", message = "模板实例化提示", file = header, line = 0, column = 0
        } });
        Assert(Property(message, "ErrorCategory").ToString() == "Message" && (string)Property(message, "Text") == "模板实例化提示", "Messages without a diagnostic code keep their text");
        Assert((int)Property(message, "Line") == -1 && (int)Property(message, "Column") == -1, "Unknown positions remain absent in the Error List");
        var fileless = project.Invoke(null, new object[] { new BuildDiagnostic {
            severity = "error", code = "LNK1561", message = "entry point must be defined"
        } });
        Assert((string)Property(fileless, "Document") == "" && (int)Property(fileless, "Line") == -1 && (int)Property(fileless, "Column") == -1, "Fileless errors project without a synthetic source location");
        Assert((string)Property(fileless, "Text") == "LNK1561: entry point must be defined", "Fileless error code and message remain visible");
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessage {
        public IntPtr Window; public uint Message; public UIntPtr WParam; public IntPtr LParam;
        public uint Time; public int X, Y; public uint Private;
    }
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    private static long NativeDialogCode(TextBox editor, Keys key)
    {
        // Query this process's hidden HWND only; no key or character input is dispatched.
        var message = new NativeMessage { Window = editor.Handle, Message = 0x0100, WParam = new UIntPtr((uint)key), LParam = new IntPtr(1) };
        IntPtr pointer = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(NativeMessage)));
        try {
            Marshal.StructureToPtr(message, pointer, false);
            return SendMessage(editor.Handle, 0x0087, new IntPtr((int)key), pointer).ToInt64();
        }
        finally { Marshal.FreeHGlobal(pointer); }
    }
    private static void NativeKeyboardContract(string root)
    {
        using (var control = Create(delegate { return new SettingsSession(root, null); })) {
            control.Visible = false;
            foreach (string field in new[] { "IncludeDirectories", "PreprocessorDefinitions" }) {
                TextBox editor = Editor(control, field);
                Assert((NativeDialogCode(editor, Keys.Return) & 0x0004) != 0, field + " must request Return from a native dialog host");
                Assert((NativeDialogCode(editor, Keys.Tab) & 0x0006) == 0, field + " must keep Tab available to dialog navigation");
                Assert((NativeDialogCode(editor, Keys.Escape) & 0x0004) == 0, field + " must keep Escape available to the dialog host");
            }
            TextBox arguments = Editor(control, "Arguments");
            Assert((NativeDialogCode(arguments, Keys.Return) & 0x0004) == 0, "Single-line arguments must retain the host's default Return action");
            Assert((NativeDialogCode(arguments, Keys.Tab) & 0x0006) == 0, "Single-line arguments must retain Tab navigation");
            Assert((NativeDialogCode(arguments, Keys.Escape) & 0x0004) == 0, "Single-line arguments must retain Escape handling");
            Assert(!Directory.Exists(root), "Native keyboard queries do not open a settings session or save state");
        }
    }
    private static void InvalidDrafts(string root)
    {
        var seed = new SettingsSession(root, null);
        seed.Draft.Defaults.IncludeDirectories = "baseline include";
        seed.Draft.Defaults.PreprocessorDefinitions = "BASELINE=1";
        seed.Apply();
        byte[] original = File.ReadAllBytes(Path.Combine(root, "settings.json"));
        using (var control = Create(delegate { return new SettingsSession(root, Path.Combine(root, "workspace")); })) {
            Call(control, "BeginSession");
            foreach (string field in new[] { "IncludeDirectories", "PreprocessorDefinitions" }) {
                string invalid = "FIRST\rSECOND";
                Editor(control, field).Text = invalid;
                Assert(Editor(control, field).Text == invalid, "Invalid compiler draft remains editable without a TextChanged exception");
                Scope(control, 1);
                Assert(Inherit(control, field).Checked && Editor(control, field).Text == invalid, "Switching scope displays an invalid inherited draft without throwing");
                Assert(!Apply(control) && ((ComboBox)Field(control, "scope")).SelectedIndex == 0, "Apply rejects the invalid draft and selects its global scope");
                Assert(((Label)Field(Row(control, field), "Error")).Text.Length > 0, "Apply associates malformed line input with its own field");
                Assert(File.ReadAllBytes(Path.Combine(root, "settings.json")).SequenceEqual(original) && Editor(control, field).Text == invalid, "Invalid draft neither saves nor loses the input");
                Call(control, "EndSession"); Call(control, "BeginSession");
                Assert(Editor(control, field).Text == (field == "IncludeDirectories" ? "baseline include" : "BASELINE=1"), "Closing and reopening cancels malformed drafts");
            }
        }
    }
    private static void Run(string root)
    {
        string first = Path.Combine(root, "workspace-one"), second = Path.Combine(root, "workspace-two");
        var seed = new SettingsSession(root, first);
        seed.Draft.Defaults.IncludeDirectories = "global headers\r\n../shared";
        seed.Draft.Defaults.PreprocessorDefinitions = "GLOBAL=1\r\nUNICODE";
        seed.Local().PreprocessorDefinitions = "";
        seed.Apply();
        string bound = first; int calls = 0;
        Func<SettingsSession> factory = delegate { calls++; return new SettingsSession(root, bound); };
        using (var control = Create(factory)) {
            Assert(calls == 0, "Construction must not load settings before BeginSession");
            Call(control, "BeginSession"); Call(control, "BeginSession");
            Assert(calls == 1, "Repeated activation must retain one captured settings session");
            Assert(((ComboBox)Field(control, "scope")).Items.Count == 2, "Workspace scope is available");
            Assert(Editor(control, "IncludeDirectories").Multiline && Editor(control, "PreprocessorDefinitions").Multiline, "Compiler fields must be multiline");
            Assert(Editor(control, "IncludeDirectories").Text.Replace("\r", "") == "global headers\n../shared", "Global include values render");
            Assert(Editor(control, "PreprocessorDefinitions").Text.Replace("\r", "") == "GLOBAL=1\nUNICODE", "Global definitions render");
            Assert(!Inherit(control, "IncludeDirectories").Visible, "Global fields do not offer inheritance");
            Assert(Effective(control, "IncludeDirectories").Contains("2") && Effective(control, "PreprocessorDefinitions").Contains("GLOBAL=1"), "Global effective values describe compiler fields");

            bound = second; Scope(control, 1);
            Assert(((SettingsSession)Field(control, "session")).Workspace == UserSettings.Key(first), "Open session stays bound when current workspace changes");
            Assert(Inherit(control, "IncludeDirectories").Checked && !Editor(control, "IncludeDirectories").Enabled, "Null workspace includes inherit and disable editor");
            Assert(Editor(control, "IncludeDirectories").Text.Contains("global headers"), "Inherited include field displays global value");
            Assert(!Inherit(control, "PreprocessorDefinitions").Checked && Editor(control, "PreprocessorDefinitions").Enabled && Editor(control, "PreprocessorDefinitions").Text == "", "Explicit empty definitions override nonempty global values");
            Assert(Effective(control, "PreprocessorDefinitions").Contains("无额外"), "Empty effective definitions are explicit");
            Inherit(control, "IncludeDirectories").Checked = false;
            Editor(control, "IncludeDirectories").Text = "local headers\r\n../../inc";
            Editor(control, "PreprocessorDefinitions").Text = "LOCAL=2";
            Assert(Apply(control), "Valid workspace compiler edits apply");
            var saved = UserSettings.Load(root);
            Assert(saved.Resolve(first).IncludeDirectories.Replace("\r", "") == "local headers\n../../inc" && saved.Resolve(first).PreprocessorDefinitions == "LOCAL=2", "Workspace compiler edits persist");
            Assert(saved.Resolve(second).IncludeDirectories == saved.Defaults.IncludeDirectories && saved.Resolve(second).PreprocessorDefinitions == saved.Defaults.PreprocessorDefinitions, "Applying a captured session does not write another workspace");
            Inherit(control, "IncludeDirectories").Checked = true;
            Assert(Apply(control) && UserSettings.Load(root).WorkspaceOverrides[UserSettings.Key(first)].IncludeDirectories == null, "Selecting inheritance persists null");
            Inherit(control, "IncludeDirectories").Checked = false; Editor(control, "IncludeDirectories").Text = "";
            Editor(control, "PreprocessorDefinitions").Text = "";
            Assert(Apply(control) && UserSettings.Load(root).Resolve(first).IncludeDirectories == "" && UserSettings.Load(root).Resolve(first).PreprocessorDefinitions == "", "Empty lists override both global fields");

            Scope(control, 0);
            Editor(control, "IncludeDirectories").Text = "updated global";
            Editor(control, "PreprocessorDefinitions").Text = "UPDATED=3";
            Assert(Apply(control), "Global compiler edits apply");
            saved = UserSettings.Load(root);
            Assert(saved.Defaults.IncludeDirectories == "updated global" && saved.Defaults.PreprocessorDefinitions == "UPDATED=3", "Global changes persist");
            Editor(control, "IncludeDirectories").Text = "discard global";
            Scope(control, 1); Editor(control, "PreprocessorDefinitions").Text = "DISCARD=1";
            Call(control, "EndSession"); Call(control, "BeginSession");
            Assert(calls == 2 && ((SettingsSession)Field(control, "session")).Workspace == UserSettings.Key(second), "A new page session reacquires the factory workspace");
            saved = UserSettings.Load(root);
            Assert(saved.Defaults.IncludeDirectories == "updated global" && saved.Resolve(first).PreprocessorDefinitions == "", "Closing without apply cancels global and workspace drafts");
            Assert(Editor(control, "IncludeDirectories").Text == "updated global", "Reopening renders saved values");

            string before = File.ReadAllText(Path.Combine(root, "settings.json"));
            Editor(control, "PreprocessorDefinitions").Text = "9INVALID=1";
            Assert(!Apply(control), "Invalid global macro is rejected");
            Assert(Editor(control, "PreprocessorDefinitions").Text == "9INVALID=1" && File.ReadAllText(Path.Combine(root, "settings.json")) == before, "Invalid input remains editable and does not save");
            Assert(((Label)Field(Row(control, "PreprocessorDefinitions"), "Error")).Text.Length > 0 && ((Label)Field(Row(control, "IncludeDirectories"), "Error")).Text == "", "Validation targets the macro row");
            Editor(control, "PreprocessorDefinitions").Text = "FIXED=1";
            Scope(control, 1); Inherit(control, "PreprocessorDefinitions").Checked = false;
            Editor(control, "PreprocessorDefinitions").Text = "BAD-NAME";
            Scope(control, 0);
            Assert(!Apply(control) && ((ComboBox)Field(control, "scope")).SelectedIndex == 1, "Workspace validation selects its owning scope");
            Assert(((Label)Field(Row(control, "PreprocessorDefinitions"), "Error")).Text.Length > 0, "Workspace validation identifies the macro field");
            Call(control, "EndSession");
        }
        using (var standalone = Create(delegate { return new SettingsSession(Path.Combine(root, "standalone"), null); })) {
            Call(standalone, "BeginSession");
            Assert(((ComboBox)Field(standalone, "scope")).Items.Count == 1, "Standalone session offers only global scope");
            Assert(Editor(standalone, "IncludeDirectories").Text == "" && Editor(standalone, "PreprocessorDefinitions").Text == "", "Fresh compiler defaults are empty");
            Assert(!Directory.Exists(Path.Combine(root, "standalone")), "Binding fresh isolated settings does not save them");
        }
    }
}
