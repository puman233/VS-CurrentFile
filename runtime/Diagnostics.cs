using System;
using System.Text.RegularExpressions;

namespace VSCurrentFile
{
    public sealed class BuildDiagnostic
    {
        public string severity { get; set; }
        public string code { get; set; }
        public string message { get; set; }
        public string file { get; set; }
        public int line { get; set; }
        public int column { get; set; }
    }

    public sealed class BuildTimings
    {
        public double environmentMs { get; set; }
        public double compileMs { get; set; }
        public double linkMs { get; set; }
        public double totalMs { get; set; }
    }

    public static class DiagnosticParser
    {
        // Match the first location delimiter; later diagnostic-shaped text belongs to the message, not the path.
        private const string Kind = @"(?<kind>fatal\s+error|(?:command\s+line\s+)?error|(?:command\s+line\s+)?warning|note|message|致命错误|错误|警告|注意|备注|消息)";
        private const string Body = Kind + @"(?:\s+(?<code>[A-Za-z]+\d{3,6}))?\s*:\s*(?<message>.*)$";
        private static readonly Regex Located = new Regex(@"^\s*(?:\d+>)?(?<file>.+?)\((?<line>\d+)(?:,(?<column>\d+))?\)\s*:\s*" + Body, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Fileless = new Regex(@"^\s*(?:\d+>)?(?:(?<origin>.+?)\s*:\s*)?" + Body, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static BuildDiagnostic Parse(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return null;
            Match match = Located.Match(line);
            string file = null, binaryOrigin = null;
            if (match.Success) file = match.Groups["file"].Value.Trim().Trim('"');
            else
            {
                match = Fileless.Match(line);
                if (!match.Success) return null;
                string origin = match.Groups["origin"].Value.Trim().Trim('"');
                if (origin.Length != 0 && !Regex.IsMatch(origin, @"^(?:LINK|CL)(?:\.exe)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                {
                    // Binary origins are context, never navigable source locations in VS's Error List.
                    if (!match.Groups["code"].Value.StartsWith("LNK", StringComparison.OrdinalIgnoreCase) ||
                        !Regex.IsMatch(origin, @"\.(?:obj|lib|exe|dll)(?:\([^\r\n]*\))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return null;
                    binaryOrigin = origin;
                }
            }
            string kind = match.Groups["kind"].Value.ToLowerInvariant();
            string severity = kind.Contains("error") || kind.Contains("错误") ? "error" : kind.Contains("warning") || kind == "警告" ? "warning" : "message";
            string code = match.Groups["code"].Value;
            if (severity != "message" && code.Length == 0) return null;
            int row, column;
            int.TryParse(match.Groups["line"].Value, out row);
            int.TryParse(match.Groups["column"].Value, out column);
            return new BuildDiagnostic { severity = severity, code = code, message = (binaryOrigin == null ? "" : binaryOrigin + " : ") + match.Groups["message"].Value,
                file = file, line = row, column = column };
        }
    }
}
