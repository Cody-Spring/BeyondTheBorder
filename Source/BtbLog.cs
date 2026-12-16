using System;
using System.Collections.Generic;
using Verse;

namespace BeyondTheBorder
{
    internal static class BtbLog
    {
        private const string Prefix = "[Beyond the Border] ";
        private static readonly HashSet<string> reported = new();
        internal static readonly bool Benchmark = GenCommandLine.TryGetCommandLineArg("btbbench", out _);

        internal static void Message(string text) => Log.Message(Prefix + text);
        internal static void Warning(string text) => Log.Warning(Prefix + text);
        internal static void Error(string text) => Log.Error(Prefix + text);

        internal static void WarnOnce(string issue, Exception cause = null)
        {
            lock (reported)
            {
                if (!reported.Add(issue)) return;
            }
            var reason = cause?.GetBaseException();
            Warning(reason == null ? issue : $"{issue} {reason.GetType().Name}: {reason.Message}");
        }
    }
}
