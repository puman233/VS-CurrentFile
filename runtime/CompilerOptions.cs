using System;
using System.Collections.Generic;
using System.IO;

namespace VSCurrentFile
{
    // Structured /I and /D values only; arbitrary compiler/linker switches are never accepted.
    public sealed class CompilerOptions
    {
        public string[] IncludeDirectories { get; private set; }
        public string[] Definitions { get; private set; }

        private CompilerOptions(string[] includes, string[] definitions)
        {
            IncludeDirectories = includes;
            Definitions = definitions;
        }

        public static string[] ParseLines(string text)
        {
            if (text == null) return new string[0];
            if (text.IndexOf('\0') >= 0) throw new ArgumentException("每项不能包含空字符。");
            var result = new List<string>();
            foreach (string line in text.Replace("\r\n", "\n").Split('\n'))
            {
                if (line.IndexOf('\r') >= 0) throw new ArgumentException("请使用 CRLF 或 LF 换行，每行填写一项。");
                string item = line.Trim();
                if (item.Length > 0) result.Add(item);
            }
            return result.ToArray();
        }

        private static void ValidateItem(string item, string field)
        {
            if (string.IsNullOrWhiteSpace(item) || item.IndexOfAny(new[] { '\0', '\r', '\n' }) >= 0)
                throw new SettingsValidationException(field, "每项不能为空或包含换行、空字符。");
        }

        private static void ValidateInclude(string item)
        {
            ValidateItem(item, "IncludeDirectories");
            if (item.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || item.IndexOfAny(new[] { '*', '?' }) >= 0)
                throw new SettingsValidationException("IncludeDirectories", "包含目录路径包含无效字符；每行填写一个不带引号的目录。");
            // Drive-relative paths depend on process state rather than the captured source directory.
            int colon = item.IndexOf(':');
            if (colon >= 0 && (colon != 1 || !IsLetter(item[0]) || item.Length < 3 || !IsSeparator(item[2]) || item.IndexOf(':', 2) >= 0))
                throw new SettingsValidationException("IncludeDirectories", "包含目录须为相对路径或完整绝对路径，不能使用驱动器相对路径。");
        }

        private static bool IsLetter(char value) => (value >= 'A' && value <= 'Z') || (value >= 'a' && value <= 'z');
        private static bool IsSeparator(char value) => value == '\\' || value == '/';

        private static void ValidateDefinition(string item)
        {
            ValidateItem(item, "PreprocessorDefinitions");
            int equal = item.IndexOf('=');
            int length = equal < 0 ? item.Length : equal;
            if (length == 0 || !(IsLetter(item[0]) || item[0] == '_'))
                throw new SettingsValidationException("PreprocessorDefinitions", "宏定义须为 NAME 或 NAME=value，名称使用 ASCII C 标识符。");
            for (int i = 1; i < length; i++)
                if (!(IsLetter(item[i]) || item[i] == '_' || (item[i] >= '0' && item[i] <= '9')))
                    throw new SettingsValidationException("PreprocessorDefinitions", "宏定义须为 NAME 或 NAME=value，名称使用 ASCII C 标识符。");
        }

        internal static void ValidateIncludeText(string text)
        {
            if (text == null) throw new SettingsValidationException("IncludeDirectories", "包含目录设置不能为空；使用空文本表示不添加目录。");
            try { foreach (string item in ParseLines(text)) ValidateInclude(item); }
            catch (ArgumentException ex) { throw new SettingsValidationException("IncludeDirectories", ex.Message); }
        }

        internal static void ValidateDefinitionText(string text)
        {
            if (text == null) throw new SettingsValidationException("PreprocessorDefinitions", "宏定义设置不能为空；使用空文本表示不添加宏。");
            try { foreach (string item in ParseLines(text)) ValidateDefinition(item); }
            catch (ArgumentException ex) { throw new SettingsValidationException("PreprocessorDefinitions", ex.Message); }
        }

        public static CompilerOptions Resolve(string source, IEnumerable<string> includes, IEnumerable<string> definitions)
        {
            string sourceDirectory = Path.GetDirectoryName(Path.GetFullPath(source));
            var resolved = new List<string>();
            var seenDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string item in includes ?? new string[0])
            {
                ValidateInclude(item);
                string path;
                try
                {
                    string combined;
                    // A root-relative path uses the source's drive, never the helper's current drive.
                    if (IsSeparator(item[0]) && (item.Length == 1 || !IsSeparator(item[1])))
                        combined = Path.Combine(Path.GetPathRoot(sourceDirectory), item.TrimStart('\\', '/'));
                    else combined = Path.IsPathRooted(item) ? item : Path.Combine(sourceDirectory, item);
                    string full = Path.GetFullPath(combined);
                    path = full.Length == Path.GetPathRoot(full).Length ? full : full.TrimEnd('\\', '/');
                }
                catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
                { throw new SettingsValidationException("IncludeDirectories", "包含目录路径无效：" + item); }
                if (!Directory.Exists(path)) throw new SettingsValidationException("IncludeDirectories", "包含目录不存在或不可访问：" + item);
                if (seenDirectories.Add(path)) resolved.Add(path);
            }
            var macros = new List<string>();
            var seenDefinitions = new HashSet<string>(StringComparer.Ordinal);
            foreach (string item in definitions ?? new string[0])
            {
                ValidateDefinition(item);
                if (seenDefinitions.Add(item)) macros.Add(item);
            }
            return new CompilerOptions(resolved.ToArray(), macros.ToArray());
        }
    }
}
