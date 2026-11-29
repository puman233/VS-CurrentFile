using System;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace VSCurrentFile
{
    // Keep result transport and the IDE responsive; the original output stream remains complete.
    internal sealed class DiagnosticBuffer
    {
        private const int MaxCount = 500, MaxMessageLength = 4096, MaxEncodedBytes = 512 * 1024;
        private readonly BuildResult result;
        private readonly List<int> sizes = new List<int>();
        private readonly JavaScriptSerializer serializer = new JavaScriptSerializer();
        private int encodedBytes;
        private bool shortened;

        internal DiagnosticBuffer(BuildResult result) { this.result = result; }
        private static int Priority(BuildDiagnostic item) => item.severity == "error" ? 2 : item.severity == "warning" ? 1 : 0;

        internal void Add(BuildDiagnostic item)
        {
            if (item == null) return;
            if (item.message != null && item.message.Length > MaxMessageLength)
            {
                int length = MaxMessageLength;
                if (char.IsHighSurrogate(item.message[length - 1]) && char.IsLowSurrogate(item.message[length])) length--;
                item.message = item.message.Substring(0, length) + "... [full text in output]";
                shortened = true;
            }
            int size = Store.Utf8.GetByteCount(serializer.Serialize(item)) + 1;
            while (result.diagnostics.Count >= MaxCount || encodedBytes + size > MaxEncodedBytes)
            {
                int index = -1;
                for (int priority = 0; priority < Priority(item) && index < 0; priority++)
                    index = result.diagnostics.FindLastIndex(old => Priority(old) == priority);
                if (index < 0) { result.diagnosticsOmitted++; return; }
                encodedBytes -= sizes[index];
                sizes.RemoveAt(index); result.diagnostics.RemoveAt(index); result.diagnosticsOmitted++;
            }
            result.diagnostics.Add(item); sizes.Add(size); encodedBytes += size;
        }

        internal void Complete()
        {
            if (result.diagnosticsOmitted == 0 && !shortened) return;
            result.diagnosticSummary = result.diagnostics.Count + " diagnostic(s) displayed; " + result.diagnosticsOmitted +
                " additional diagnostic(s) omitted." + (shortened ? " Long messages were shortened." : "") +
                " See VS Current File output (CLI: standard output) for the complete diagnostics.";
        }
    }
}
