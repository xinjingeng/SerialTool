using System;
using System.Windows.Forms;
using System.IO;

namespace SerialToolWithBESLog
{
    static class Program
    {
        internal static void Diagnostic(string message)
        {
            try {
                File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"SerialTool.runtime.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")+"  "+System.Diagnostics.Process.GetCurrentProcess().Id+"  "+message+Environment.NewLine);
            } catch (IOException) {} catch (UnauthorizedAccessException) {}
        }

        [STAThread]
        static void Main()
        {
            Diagnostic("start");
            AppDomain.CurrentDomain.UnhandledException += (s,e)=>Diagnostic("unhandled: "+e.ExceptionObject);
            AppDomain.CurrentDomain.ProcessExit += (s,e)=>Diagnostic("process exit");
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s,e)=> {
                Diagnostic("UI exception: "+e.Exception);
                MessageBox.Show("操作未完成，详细信息已写入 SerialTool.runtime.log。\n"+e.Exception.Message,
                    "SerialTool",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            };
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using(var form=new MainForm()) {
                form.FormClosed+=(s,e)=>Diagnostic("closed: "+e.CloseReason);
                Application.Run(form);
            }
        }
    }
}
