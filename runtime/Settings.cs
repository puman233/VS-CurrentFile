using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Web.Script.Serialization;

namespace VSCurrentFile
{
    public sealed class DirectorySettings
    {
        public string Kind { get; set; } = "Source";
        public string CustomPath { get; set; } = "";
        public DirectorySettings Copy() => new DirectorySettings { Kind = Kind, CustomPath = CustomPath };
    }

    // Null means inherit. An empty string is an explicit workspace override.
    public sealed class SettingsValues
    {
        public string Mode { get; set; }
        public string Configuration { get; set; }
        public string CStandard { get; set; }
        public string CppStandard { get; set; }
        public string Arguments { get; set; }
        public string IncludeDirectories { get; set; }
        public string PreprocessorDefinitions { get; set; }
        public DirectorySettings WorkingDirectory { get; set; }
        public bool? DeleteExeOnExit { get; set; }
        public static readonly PropertyInfo[] Fields = typeof(SettingsValues).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        public static SettingsValues Factory() => new SettingsValues {
            Mode = "CurrentFile", Configuration = "Debug", CStandard = "c17", CppStandard = "c++20",
            Arguments = "", IncludeDirectories = "", PreprocessorDefinitions = "",
            WorkingDirectory = new DirectorySettings(), DeleteExeOnExit = true
        };
        public SettingsValues Copy()
        {
            var result = new SettingsValues(); Overlay(result, this); return result;
        }
        public static void Overlay(SettingsValues target, SettingsValues values)
        {
            if (values == null) return;
            foreach (var field in Fields)
            {
                object value = field.GetValue(values, null);
                if (value != null) field.SetValue(target, CopyValue(value), null);
            }
        }
        internal static object CopyValue(object value) => value is DirectorySettings directory ? directory.Copy() : value;
        internal static bool Equal(object left, object right)
        {
            if (left is DirectorySettings a && right is DirectorySettings b)
                return a.Kind == b.Kind && string.Equals(a.CustomPath, b.CustomPath, StringComparison.OrdinalIgnoreCase);
            return Equals(left, right);
        }
        public static void Validate(SettingsValues value, bool checkDirectory)
        {
            if (value.Mode != "CurrentFile" && value.Mode != "NativeProject") throw new SettingsValidationException("Mode", "请选择当前文件或原生项目模式。");
            if (value.Configuration != "Debug" && value.Configuration != "Release") throw new SettingsValidationException("Configuration", "请选择 Debug 或 Release。");
            if (value.CStandard != "c11" && value.CStandard != "c17") throw new SettingsValidationException("CStandard", "请选择 C11 或 C17。");
            if (!new[] { "c++14", "c++17", "c++20" }.Contains(value.CppStandard)) throw new SettingsValidationException("CppStandard", "请选择受支持的 C++ 标准。");
            if (value.Arguments == null || value.Arguments.IndexOfAny(new[] { '\0', '\r', '\n' }) >= 0) throw new SettingsValidationException("Arguments", "启动参数不能包含换行或空字符。");
            CompilerOptions.ValidateIncludeText(value.IncludeDirectories);
            CompilerOptions.ValidateDefinitionText(value.PreprocessorDefinitions);
            if (!value.DeleteExeOnExit.HasValue) throw new SettingsValidationException("DeleteExeOnExit", "请选择退出清理设置。");
            var directory = value.WorkingDirectory;
            if (directory == null || !new[] { "Source", "Workspace", "Custom" }.Contains(directory.Kind)) throw new SettingsValidationException("WorkingDirectory", "请选择工作目录类型。");
            if (directory.Kind == "Custom")
            {
                string path = directory.CustomPath;
                bool absolute = !string.IsNullOrWhiteSpace(path) && Path.IsPathRooted(path) && !string.IsNullOrEmpty(Path.GetPathRoot(path)) &&
                    (path.StartsWith(@"\\", StringComparison.Ordinal) || (path.Length > 2 && path[1] == ':' && (path[2] == '\\' || path[2] == '/')));
                if (!absolute) throw new SettingsValidationException("WorkingDirectory", "请选择自定义工作目录的绝对路径。");
                try { Path.GetFullPath(path); }
                catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
                { throw new SettingsValidationException("WorkingDirectory", "自定义工作目录路径无效。"); }
                if (checkDirectory && !Directory.Exists(path)) throw new SettingsValidationException("WorkingDirectory", "自定义工作目录不存在或不可访问。");
            }
        }
        public string ResolveWorkingDirectory(string source, string workspace)
        {
            Validate(this, true);
            string result = Path.GetDirectoryName(Path.GetFullPath(source));
            if (WorkingDirectory.Kind == "Custom") result = Path.GetFullPath(WorkingDirectory.CustomPath);
            else if (WorkingDirectory.Kind == "Workspace" && !string.IsNullOrEmpty(workspace))
                result = File.Exists(workspace) ? Path.GetDirectoryName(Path.GetFullPath(workspace)) : Path.GetFullPath(workspace);
            if (!Directory.Exists(result)) throw new SettingsValidationException("WorkingDirectory", "程序工作目录不存在或不可访问。");
            return result;
        }
    }

    public sealed class SettingsValidationException : InvalidOperationException
    {
        public string Field { get; private set; }
        public bool WorkspaceScope { get; internal set; }
        public SettingsValidationException(string field, string message) : base(message) { Field = field; }
    }

    public sealed class UserSettings
    {
        public int SchemaVersion { get; set; } = 3;
        public SettingsValues Defaults { get; set; } = SettingsValues.Factory();
        public Dictionary<string, SettingsValues> WorkspaceOverrides { get; set; } = new Dictionary<string, SettingsValues>(StringComparer.OrdinalIgnoreCase);
        [ScriptIgnore] public string Warning { get; internal set; }
        public static UserSettings Load(string root) => SettingsStore.Load(root);
        public SettingsValues Resolve(string workspace)
        {
            var values = SettingsValues.Factory(); SettingsValues.Overlay(values, Defaults);
            SettingsValues local;
            if (!string.IsNullOrEmpty(workspace) && WorkspaceOverrides.TryGetValue(Key(workspace), out local)) SettingsValues.Overlay(values, local);
            return values;
        }
        public bool CurrentFile(string workspace) => Resolve(workspace).Mode == "CurrentFile";
        public static string Key(string workspace)
        {
            if (workspace.Length == 2 && workspace[1] == ':') workspace += "\\";
            string full = Path.GetFullPath(workspace);
            return (full.Length == Path.GetPathRoot(full).Length ? full : full.TrimEnd('\\', '/')).ToUpperInvariant();
        }
        public UserSettings Copy() => new JavaScriptSerializer().Deserialize<UserSettings>(new JavaScriptSerializer().Serialize(this));
    }

    public static class SettingsStore
    {
        private sealed class LegacySettings
        {
            public string Configuration { get; set; } = "Debug";
            public bool DeleteExeOnExit { get; set; } = true;
            public bool DefaultCurrentFile { get; set; } = true;
            public Dictionary<string, bool> Workspaces { get; set; } = new Dictionary<string, bool>();
        }
        private static T Locked<T>(string root, Func<T> action)
        {
            string name = "Local\\VSCurrentFileSettings-" + Store.Hash(Path.GetFullPath(Path.Combine(root, "settings.json")).ToUpperInvariant());
            using (var mutex = new Mutex(false, name))
            {
                bool held = false;
                try
                {
                    try { held = mutex.WaitOne(TimeSpan.FromSeconds(5)); } catch (AbandonedMutexException) { held = true; }
                    if (!held) throw new IOException("配置正由其他 VS 窗口保存，请稍后重试。");
                    return action();
                }
                finally { if (held) mutex.ReleaseMutex(); }
            }
        }
        public static UserSettings Load(string root) => Locked(root, () => Read(root));
        public static UserSettings Update(string root, Action<UserSettings> change) => Locked(root, () => {
            var settings = Read(root); change(settings); Validate(settings);
            string file = Path.Combine(root, "settings.json"); Store.Within(file, root); Store.Write(file, settings); return settings;
        });
        private static void Validate(UserSettings settings)
        {
            if (settings.SchemaVersion != 3) throw new SettingsValidationException("Mode", "配置格式版本无效。");
            if (settings.Defaults == null || settings.WorkspaceOverrides == null) throw new SettingsValidationException("Mode", "配置结构不完整。");
            SettingsValues.Validate(settings.Resolve(null), false);
            var normalized = new Dictionary<string, SettingsValues>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in settings.WorkspaceOverrides)
            {
                if (pair.Value == null) throw new SettingsValidationException("Mode", "工作区配置无效。");
                normalized[UserSettings.Key(pair.Key)] = pair.Value;
                var value = settings.Resolve(null); SettingsValues.Overlay(value, pair.Value); SettingsValues.Validate(value, false);
            }
            settings.WorkspaceOverrides = normalized;
        }
        private static Dictionary<string, object> ObjectValue(object value, string field)
        {
            var result = value as Dictionary<string, object>;
            if (result == null) throw new ArgumentException("Invalid settings JSON object: " + field);
            return result;
        }
        private static bool Named(string actual, string expected) => string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
        private static void ValidateValueTypes(Dictionary<string, object> values)
        {
            // JavaScriptSerializer otherwise converts numbers/bools to strings and strings to bools.
            foreach (var pair in values)
            {
                var field = SettingsValues.Fields.FirstOrDefault(candidate => Named(pair.Key, candidate.Name));
                if (field == null || pair.Value == null) continue; // Unknown fields are compatible; null inherits.
                if (field.PropertyType == typeof(string))
                {
                    if (!(pair.Value is string)) throw new ArgumentException("Invalid settings JSON string: " + field.Name);
                }
                else if (field.PropertyType == typeof(bool?))
                {
                    if (!(pair.Value is bool)) throw new ArgumentException("Invalid settings JSON boolean: " + field.Name);
                }
                else if (field.PropertyType == typeof(DirectorySettings))
                {
                    foreach (var directory in ObjectValue(pair.Value, field.Name))
                        if ((Named(directory.Key, "Kind") || Named(directory.Key, "CustomPath")) && directory.Value != null && !(directory.Value is string))
                            throw new ArgumentException("Invalid settings JSON string: " + field.Name + "." + directory.Key);
                }
            }
        }
        private static void ValidateDocumentTypes(Dictionary<string, object> raw, bool legacy)
        {
            foreach (var pair in raw)
            {
                if (legacy)
                {
                    if (Named(pair.Key, "Configuration") && pair.Value != null && !(pair.Value is string))
                        throw new ArgumentException("Invalid legacy settings configuration type.");
                    if ((Named(pair.Key, "DeleteExeOnExit") || Named(pair.Key, "DefaultCurrentFile")) && !(pair.Value is bool))
                        throw new ArgumentException("Invalid legacy settings boolean type.");
                    if (Named(pair.Key, "Workspaces") && pair.Value != null)
                        foreach (var workspace in ObjectValue(pair.Value, pair.Key))
                            if (!(workspace.Value is bool)) throw new ArgumentException("Invalid legacy workspace mode type.");
                }
                else if (Named(pair.Key, "Defaults") && pair.Value != null)
                    ValidateValueTypes(ObjectValue(pair.Value, pair.Key));
                else if (Named(pair.Key, "WorkspaceOverrides") && pair.Value != null)
                    foreach (var workspace in ObjectValue(pair.Value, pair.Key))
                        ValidateValueTypes(ObjectValue(workspace.Value, pair.Key));
            }
        }
        private static bool FutureVersion(object version) =>
            (version is int && (int)version > 3) || (version is long && (long)version > 3) ||
            (version is decimal && (decimal)version > 3) || (version is double && (double)version > 3);
        private static UserSettings Read(string root)
        {
            string file = Path.Combine(root, "settings.json"); Store.Within(file, root);
            if (!File.Exists(file)) return new UserSettings();
            // I/O errors remain outside the parse/recovery path: never overwrite an unreadable file.
            string text = File.ReadAllText(file, Store.Utf8);
            UserSettings result = null;
            bool legacy = false, corrupt = false;
            try
            {
                var serializer = new JavaScriptSerializer();
                var raw = serializer.DeserializeObject(text) as Dictionary<string, object>;
                if (raw == null) throw new ArgumentException("Settings must be an object.");
                var versions = raw.Where(pair => Named(pair.Key, "SchemaVersion")).Select(pair => pair.Value).ToList();
                if (versions.Count != 0)
                {
                    // A newer numeric version may exceed Int32; never recover over that document.
                    if (versions.Any(FutureVersion)) throw new NotSupportedException("配置来自更新版本，当前版本不会覆盖它。请升级扩展。");
                    if (versions.Count != 1) throw new ArgumentException("Ambiguous settings schema version.");
                    object version = versions[0];
                    if (!(version is int)) throw new ArgumentException("Invalid settings schema version.");
                    int schema = (int)version;
                    if (schema != 2 && schema != 3) throw new ArgumentException("Unknown settings schema.");
                    ValidateDocumentTypes(raw, false);
                    result = serializer.Deserialize<UserSettings>(text);
                    if (schema == 2)
                    {
                        legacy = true;
                        result.SchemaVersion = 3;
                        if (result.Defaults != null)
                        {
                            result.Defaults.IncludeDirectories = result.Defaults.IncludeDirectories ?? "";
                            result.Defaults.PreprocessorDefinitions = result.Defaults.PreprocessorDefinitions ?? "";
                        }
                    }
                }
                else
                {
                    if (raw.Keys.Any(key => Named(key, "Defaults") || Named(key, "WorkspaceOverrides"))) throw new ArgumentException("Missing schema version.");
                    ValidateDocumentTypes(raw, true);
                    var old = serializer.Deserialize<LegacySettings>(text);
                    result = new UserSettings(); legacy = true;
                    result.Defaults.Configuration = old.Configuration;
                    result.Defaults.DeleteExeOnExit = old.DeleteExeOnExit;
                    result.Defaults.Mode = old.DefaultCurrentFile ? "CurrentFile" : "NativeProject";
                    foreach (var pair in old.Workspaces ?? new Dictionary<string, bool>())
                        result.WorkspaceOverrides[UserSettings.Key(pair.Key)] = new SettingsValues { Mode = pair.Value ? "CurrentFile" : "NativeProject" };
                }
                Validate(result);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is FormatException || ex is OverflowException || ex is InvalidCastException)
            { corrupt = true; }
            if (corrupt)
            {
                result = new UserSettings(); result.Defaults.Mode = "NativeProject";
                Backup(root, file, "recovered");
                result.Warning = "配置损坏，原件已备份；已恢复为原生项目模式，可在设置中重新启用当前文件模式。";
            }
            else if (legacy)
            {
                Backup(root, file, "migrated"); result.Warning = "旧配置已备份并迁移，原有模式和构建选项已保留。";
            }
            if (corrupt || legacy)
            {
                Store.Write(file, result);
                Store.Audit(root, new { phase = corrupt ? "settings-recovered" : "settings-migrated", utc = DateTime.UtcNow });
            }
            return result;
        }
        private static void Backup(string root, string file, string reason)
        {
            string backup = Path.Combine(root, "Backups", "settings-" + reason + "-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff") + "-" + Guid.NewGuid().ToString("N") + ".json");
            Store.Within(backup, root); Directory.CreateDirectory(Path.GetDirectoryName(backup)); File.Copy(file, backup, false);
        }
    }

    // A dialog owns one draft, anchored to one workspace. Only changed fields are committed.
    public sealed class SettingsSession
    {
        private readonly string root;
        private UserSettings baseline;
        private bool resetGlobal, resetWorkspace;
        public string Workspace { get; private set; }
        public UserSettings Draft { get; private set; }
        public string Warning { get; private set; }
        public SettingsSession(string root, string workspace)
        {
            this.root = root; Workspace = string.IsNullOrEmpty(workspace) ? null : UserSettings.Key(workspace);
            baseline = UserSettings.Load(root); Warning = baseline.Warning; Draft = baseline.Copy();
        }
        public SettingsValues Local()
        {
            if (Workspace == null) throw new InvalidOperationException("当前没有工作区。");
            SettingsValues values;
            if (!Draft.WorkspaceOverrides.TryGetValue(Workspace, out values)) Draft.WorkspaceOverrides[Workspace] = values = new SettingsValues();
            return values;
        }
        public void ResetGlobal() { Draft.Defaults = SettingsValues.Factory(); resetGlobal = true; }
        public void ResetWorkspace() { if (Workspace != null) { Draft.WorkspaceOverrides.Remove(Workspace); resetWorkspace = true; } }
        private static bool Changed(SettingsValues before, SettingsValues after) => SettingsValues.Fields.Any(field => !SettingsValues.Equal(field.GetValue(before, null), field.GetValue(after, null)));
        private static void MergeChanges(SettingsValues before, SettingsValues after, SettingsValues target, bool all)
        {
            foreach (var field in SettingsValues.Fields)
                if (all || !SettingsValues.Equal(field.GetValue(before, null), field.GetValue(after, null))) field.SetValue(target, SettingsValues.CopyValue(field.GetValue(after, null)), null);
        }
        public void Apply()
        {
            SettingsValues oldLocal = new SettingsValues(), local = new SettingsValues();
            if (Workspace != null) { baseline.WorkspaceOverrides.TryGetValue(Workspace, out oldLocal); Draft.WorkspaceOverrides.TryGetValue(Workspace, out local); }
            oldLocal = oldLocal ?? new SettingsValues(); local = local ?? new SettingsValues();
            bool globalChanged = resetGlobal || Changed(baseline.Defaults, Draft.Defaults);
            bool localChanged = Workspace != null && (resetWorkspace || Changed(oldLocal, local));
            if (globalChanged) SettingsValues.Validate(Draft.Resolve(null), true);
            if (localChanged)
            {
                try { SettingsValues.Validate(Draft.Resolve(Workspace), true); }
                catch (SettingsValidationException ex) { ex.WorkspaceScope = true; throw; }
            }
            if (!globalChanged && !localChanged) return;
            var originalLocal = oldLocal; var draftLocal = local;
            var saved = SettingsStore.Update(root, latest => {
                if (globalChanged) MergeChanges(baseline.Defaults, Draft.Defaults, latest.Defaults, resetGlobal);
                if (localChanged)
                {
                    SettingsValues target;
                    if (!latest.WorkspaceOverrides.TryGetValue(Workspace, out target)) target = new SettingsValues();
                    MergeChanges(originalLocal, draftLocal, target, resetWorkspace);
                    if (SettingsValues.Fields.All(field => field.GetValue(target, null) == null)) latest.WorkspaceOverrides.Remove(Workspace);
                    else latest.WorkspaceOverrides[Workspace] = target;
                }
            });
            baseline = saved; Draft = saved.Copy(); resetGlobal = resetWorkspace = false; Warning = saved.Warning;
        }
    }
}
