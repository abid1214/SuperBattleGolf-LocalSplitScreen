using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace SbgSplitScreen.Platform
{
    /// <summary>
    /// Starts a child process with CreateProcessW so we control handle inheritance (off, so the child never
    /// holds on to our sockets/files) and the environment block (UnityDoorstop's DOORSTOP_* variables must not
    /// leak into the child, or Doorstop would think it already ran and skip loading BepInEx there).
    /// </summary>
    internal static class ProcessLauncher
    {
        private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFO
        {
            public int cb;
            public string lpReserved, lpDesktop, lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2;
            public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION
        {
            public IntPtr hProcess, hThread;
            public int dwProcessId, dwThreadId;
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CreateProcessW(string lpApplicationName, StringBuilder lpCommandLine,
            IntPtr lpProcessAttributes, IntPtr lpThreadAttributes, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandles,
            uint dwCreationFlags, IntPtr lpEnvironment, string lpCurrentDirectory,
            ref STARTUPINFO lpStartupInfo, out PROCESS_INFORMATION lpProcessInformation);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr hObject);

        private const int StartfUseShowWindow = 0x1;
        private const short SwShowNoActivate = 4;

        /// <summary>
        /// Returns the new process. The returned <see cref="System.Diagnostics.Process"/> is opened while our own
        /// creation handle is still open, so it is guaranteed to be the child (its id can't have been reused), and it
        /// keeps the id reserved for as long as the caller holds it.
        /// </summary>
        public static System.Diagnostics.Process Start(string exePath, IEnumerable<string> args, string workingDirectory,
            Func<string, bool> dropEnvironmentVariable)
        {
            var cmd = new StringBuilder();
            cmd.Append(QuoteArgument(exePath));
            foreach (var a in args)
            {
                cmd.Append(' ');
                cmd.Append(QuoteArgument(a));
            }

            var env = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (DictionaryEntry e in Environment.GetEnvironmentVariables())
            {
                var key = (string)e.Key;
                if (string.IsNullOrEmpty(key) || dropEnvironmentVariable(key)) continue;
                env[key] = (string)e.Value ?? "";
            }
            var block = new StringBuilder();
            foreach (var kv in env)
                block.Append(kv.Key).Append('=').Append(kv.Value).Append('\0');
            block.Append('\0');

            IntPtr envPtr = Marshal.StringToHGlobalUni(block.ToString());
            try
            {
                // The new window must not take the keyboard from player 1: show it without activating it.
                var si = new STARTUPINFO
                {
                    cb = Marshal.SizeOf(typeof(STARTUPINFO)),
                    dwFlags = StartfUseShowWindow,
                    wShowWindow = SwShowNoActivate,
                };
                if (!CreateProcessW(exePath, cmd, IntPtr.Zero, IntPtr.Zero, false, CREATE_UNICODE_ENVIRONMENT,
                        envPtr, workingDirectory, ref si, out var pi))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                try
                {
                    return System.Diagnostics.Process.GetProcessById(pi.dwProcessId);
                }
                finally
                {
                    CloseHandle(pi.hThread);
                    CloseHandle(pi.hProcess);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(envPtr);
            }
        }

        /// <summary>Quotes one argument so CommandLineToArgvW / the MS C runtime parse it back unchanged.</summary>
        public static string QuoteArgument(string arg)
        {
            if (arg == null) return "\"\"";
            if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '\n', '\v', '"' }) < 0) return arg;

            var sb = new StringBuilder();
            sb.Append('"');
            for (int i = 0; i < arg.Length; i++)
            {
                int backslashes = 0;
                while (i < arg.Length && arg[i] == '\\')
                {
                    backslashes++;
                    i++;
                }
                if (i == arg.Length)
                {
                    sb.Append('\\', backslashes * 2);
                    break;
                }
                if (arg[i] == '"')
                {
                    sb.Append('\\', backslashes * 2 + 1);
                    sb.Append('"');
                }
                else
                {
                    sb.Append('\\', backslashes);
                    sb.Append(arg[i]);
                }
            }
            sb.Append('"');
            return sb.ToString();
        }
    }
}
