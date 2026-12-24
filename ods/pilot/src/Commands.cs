// Judges a PowerShell command before it runs. Only plain look-ups run without a question, and some commands never run.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace WindowFall.Pilot
{
    public static class Commands
    {
        const RegexOptions Loose = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        // Each says why in words the owner understands.
        static readonly string[,] Never = {
            { @"(stop-process|spps|\bkill\b|taskkill).*(-f\b|-force|/f\b)", "Pilot does not force apps to close, because unsaved work would be lost. Use close." },
            { @"(stop-process|spps|\bkill\b|taskkill)[^;|]*\b(explorer|dwm|winlogon|csrss|lsass|svchost|services|wininit|smss)\b", "Pilot does not stop parts of Windows." },
            { @"\b(format-volume|clear-disk|initialize-disk|remove-partition|diskpart|format(\.com)?\s+[a-z]:|cipher\s+/w|vssadmin|wbadmin|bcdedit|bootrec|reagentc)\b", "Pilot does not touch disks or how Windows starts." },
            { @"\b(set-mppreference|add-mppreference|uninstall-windowsfeature|netsh\s+(adv)?firewall|set-netfirewall\w*|disable-netfirewall\w*|new-netfirewall\w*|remove-netfirewall\w*|enablelua|set-executionpolicy|disable-\w*(defender|protection|restore)\w*|disable-computerrestore)\b", "Pilot does not change your PC's protection." },
            { @"\b(schtasks|register-scheduledtask|register-scheduledjob|new-scheduledtask\w*|new-service|sc(\.exe)?\s+(create|config)|register-\w*event|start-job|start-threadjob|register-wmievent|set-wmiinstance)\b|currentversion\\run|start-?up\\|-windowstyle\s+hid\w*|-w\s+hid\w*|\bnohup\b", "Pilot does not leave anything running or set anything to run later." },
            { @"\b(invoke-expression|iex)\b|downloadstring|frombase64string|\s-e(nc|ncodedcommand)?\s+[a-z0-9+/=]{16,}|\bmshta\b|\bregsvr32\b|\brundll32\b|\bbitsadmin\b|\bcertutil\b", "Pilot does not run hidden or downloaded code." },
            { @"\b(net\s+user|net\s+localgroup|new-localuser|set-localuser|add-localgroupmember|remove-localuser|get-credential|get-storedcredential|cmdkey|vaultcmd)\b|\\login data|\\cookies\b|\.ssh\\|\bmimikatz\b", "Pilot does not touch accounts, passwords or keys." },
            { @"-verb\s+runas|\brunas\b|\bsudo\b|\bpsexec\b", "Pilot does not ask Windows for administrator rights." },
            { @"\bhklm:|\bhkey_local_machine\b|\breg(\.exe)?\s+(delete|import)\b", "Pilot does not change Windows' own registry." },
            { @"(remove-item|\brm\b|\bdel\b|\berase\b|\brd\b|\brmdir\b|\bri\b).*(\\\*|\s\*|[a-z]:\\?['""]?\s*($|[;|-])|\$home\b['""]?\s*($|[;|-])|\$env:userprofile['""]?\s*($|[;|-])|windows\\|program files|appdata)", "Pilot does not delete whole folders of your PC." } };
        static readonly string[,] Changes = {
            { @"\b(remove-item|clear-content|clear-recyclebin|rm|del|erase|rd|rmdir|ri)\b|deletefile|::delete|\.delete\(|sendtorecyclebin", "This deletes something." },
            { @"\b(invoke-webrequest|invoke-restmethod|iwr|irm|curl|wget|start-bitstransfer)\b|webclient|httpclient", "This uses the internet, for example to download a file or send something." },
            { @"\b(winget|choco|scoop|msiexec|install-\w+|uninstall-\w+|add-appxpackage|remove-appxpackage|npm|pip|pip3)\b", "This installs or removes software." },
            { @"\b(stop-computer|restart-computer|shutdown|logoff)\b", "This turns off or restarts your PC." },
            { @"\b(stop-process|spps|kill|taskkill|stop-service)\b", "This closes a running app." },
            { @"\b(move-item|rename-item|copy-item|new-item|set-content|add-content|out-file|mkdir|md|mv|move|ren|cp|copy|expand-archive|compress-archive)\b|\.save\(|>", "This changes files on your PC." },
            { @"\b(set-itemproperty|new-itemproperty|remove-itemproperty|reg(\.exe)?|set-\w+)\b|systemparametersinfo", "This changes a setting on your PC." } };

        // Commands that only look. Reading a file's text is not one of them, since the text goes to Claude.
        static readonly HashSet<string> Looks = new HashSet<string>(("get-childitem gci dir ls get-item get-itemproperty get-process gps get-service get-date get-volume get-psdrive get-disk get-physicaldisk get-computerinfo get-ciminstance get-hotfix get-uptime get-timezone get-culture get-location get-filehash get-appxpackage " +
            "get-startapps get-printer get-netadapter get-netipaddress get-netconnectionprofile test-path resolve-path split-path join-path measure-object measure select-object select sort-object sort where-object where group-object group format-table ft format-list fl out-string write-output echo hostname whoami").Split(' '), StringComparer.OrdinalIgnoreCase);

        public static Ruling Check(string command)
        {
            string c = command ?? "", flat = c.Replace("`", "").Replace("^", ""); // a stray backtick must not hide a word
            for (int i = 0; i < Never.GetLength(0); i++) if (Regex.IsMatch(flat, Never[i, 0], Loose | RegexOptions.Singleline)) return Ruling.Refuse(Never[i, 1]);
            if (OnlyLooks(c)) return Ruling.Allow();
            for (int i = 0; i < Changes.GetLength(0); i++) if (Regex.IsMatch(flat, Changes[i, 0], Loose)) return Ruling.Ask(Changes[i, 1]);
            return Ruling.Ask("This runs a command on your PC.");
        }

        // True only when every single word that could start a command is on the list. Anything unusual counts as a change.
        public static bool OnlyLooks(string c)
        {
            if (string.IsNullOrWhiteSpace(c) || c.Length > 600) return false;
            if (Regex.IsMatch(c, @"[`&>=\[\]]|::|\.\w+\s*\(|\$\(|@|\\\\|//|\b(env|hk\w+|registry|cert|function|variable|alias|wsman):|\$env|\bcomputername\b|\bcimsession\b", Loose)) return false; // calls, assignments, other drives and other PCs
            foreach (Match m in Regex.Matches(c, @"(?<![\w\\/.:-])[a-z]+-[a-z]+\b", Loose)) if (!Looks.Contains(m.Value)) return false;
            foreach (string part in Regex.Split(c, @"[|;{}()\r\n]"))
            {
                string p = part.Trim(); if (p.Length == 0 || p.StartsWith("$_")) continue; string first = Regex.Match(p, @"^\S+").Value;
                if (Regex.IsMatch(p, @"^\.\w+$|^\.\w+\s*/\s*\d+\s*[kmgt]?b?$|^-\w+(\s+[\w.:'""*\\ -]+)?$|^['""][^'""]*['""]$|^\d+$", Loose)) continue; // .Count, the rest of the parameters, a text or a number
                if (!Looks.Contains(first)) return false;
            }
            return true;
        }
    }

    // Everything in it ends together with Pilot, even when Pilot is ended by force.
    public class Leash : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct Limits { public long A, B; public uint Flags; public UIntPtr C, D; public uint E; public UIntPtr F; public uint G, H; public ulong I, J, K, L, M, N; public UIntPtr O, P, Q, R; }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int kind, ref Limits l, int size);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        IntPtr job;
        public Leash() { job = CreateJobObject(IntPtr.Zero, null); Limit(0x2000); }
        void Limit(uint flags) { var l = new Limits { Flags = flags }; if (!SetInformationJobObject(job, 9, ref l, Marshal.SizeOf(typeof(Limits)))) throw new System.ComponentModel.Win32Exception(); }
        public void Hold(System.Diagnostics.Process p) { try { AssignProcessToJobObject(job, p.Handle); } catch (InvalidOperationException) { } } // it already ended
        public void LetGo() { Limit(0); } // what it opened for the owner may stay
        public void Dispose() { if (job != IntPtr.Zero) CloseHandle(job); job = IntPtr.Zero; }
    }
}
