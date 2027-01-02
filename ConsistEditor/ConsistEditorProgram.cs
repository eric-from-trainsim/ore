using System;
using System.IO;
using System.Windows.Forms;
using ORE.ConsistEditor.Forms;

namespace ORE.ConsistEditor
{
    public static class ConsistEditorProgram
    {
        public const string ProgramName = "ORE-ConsistEditor.exe";

        public static bool IsThis =>
            string.Equals(Path.GetFileName(Environment.ProcessPath ?? ""), ProgramName, StringComparison.OrdinalIgnoreCase);

        [STAThread]
        public static void Run(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) => ShowError(e.ExceptionObject as Exception);
            Application.ThreadException += (s, e) => ShowError(e.Exception);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

            try
            {
                ConsistEditorLog.Start();
                ShapeViewerLog.FilePrefix = "ORE-ConsistEditor";

                string initialRoot = (args != null && args.Length > 0 && Directory.Exists(args[0]))
                    ? args[0]
                    : string.Empty;

                using (var form = new ConsistEditorForm(initialRoot))
                {
                    Application.Run(form);
                }
            }
            catch (Exception error)
            {
                ShowError(error);
            }
        }

        private static void ShowError(Exception error)
        {
            ConsistEditorLog.Error("Unhandled", error);
            MessageBox.Show(
                "ORE Consist Editor failed to start:\n\n" + error + "\n\nLog: " + ConsistEditorLog.FilePath,
                "ORE Consist Editor",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }
}