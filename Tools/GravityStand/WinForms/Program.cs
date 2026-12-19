using System;
using System.IO;
using System.Windows.Forms;

namespace GravityStand.Win
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string smokePng = null;
            string smokeEnd = null;
            string smokeJump = null;
            string smokeBody = null;
            string smokeFit = null;
            string smokeTab = null;
            string smokeCompare = null;
            string smokeEvent = null;
            string smokePlan = null;
            string smokeEphemeris = null;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--smoke" && i + 1 < args.Length) smokePng = Path.GetFullPath(args[++i]);
                else if (a == "--smoke-end" && i + 1 < args.Length) smokeEnd = args[++i];
                else if (a == "--smoke-jump" && i + 1 < args.Length) smokeJump = args[++i];
                else if (a == "--smoke-body" && i + 1 < args.Length) smokeBody = args[++i];
                else if (a == "--smoke-fit" && i + 1 < args.Length) smokeFit = args[++i];
                else if (a == "--smoke-tab" && i + 1 < args.Length) smokeTab = args[++i];
                else if (a == "--smoke-compare" && i + 1 < args.Length) smokeCompare = args[++i];
                else if (a == "--smoke-event" && i + 1 < args.Length) smokeEvent = args[++i];
                else if (a == "--smoke-plan" && i + 1 < args.Length) smokePlan = args[++i];
                else if (a == "--smoke-ephemeris" && i + 1 < args.Length) smokeEphemeris = args[++i];
            }

            Application.Run(new MainForm(smokePng, smokeEnd, smokeJump, smokeBody, smokeFit, smokeTab, smokeCompare, smokeEvent, smokePlan, smokeEphemeris));
        }
    }
}
