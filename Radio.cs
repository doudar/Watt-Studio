using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
namespace WattStudio;

record Radio(string Id, string Name, int Problem, bool Started)
{
    public bool Active => Started && Problem == 0;
    public string Description => Active ? "Active" : Problem == 22 ? "Disabled" : Problem == 0 ? "Inactive" : $"Windows code {Problem}";
    const int Flags = 0x102; // PRESENT | SERVICE
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern int CM_Get_Device_ID_List_SizeW(out int len, string filter, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] ids, int size, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern int CM_Locate_DevNodeW(out int node, string id, int flags);
    [DllImport("cfgmgr32.dll")]
    static extern int CM_Get_DevNode_Status(out int status, out int problem, int node, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern int CM_Get_DevNode_Registry_PropertyW(int node, int property, out int type, [Out] byte[] buffer, ref int size, int flags);
    static string Prop(int node, int property)
    {
        var buffer = new byte[2048];
        int length = buffer.Length;
        return CM_Get_DevNode_Registry_PropertyW(node, property, out _, buffer, ref length, 0) == 0 ?
            Encoding.Unicode.GetString(buffer, 0, length).TrimEnd('\0') : "";
    }
    public static Radio[] List()
    {
        if (!OperatingSystem.IsWindows()) return [];
        const string service = "BTHUSB";
        if (CM_Get_Device_ID_List_SizeW(out int size, service, Flags) != 0) return [];
        var ids = new char[size];
        if (CM_Get_Device_ID_ListW(service, ids, size, Flags) != 0) return [];
        var result = new List<Radio>();
        foreach (string id in new string(ids).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!id.StartsWith(@"USB\VID_", StringComparison.OrdinalIgnoreCase) ||
                CM_Locate_DevNodeW(out int node, id, 0) != 0 || CM_Get_DevNode_Status(out int status, out int issue, node, 0) != 0) continue;
            string name = Prop(node, 13);
            if (name.Length == 0) name = Prop(node, 1);
            result.Add(new Radio(id, name.Length > 0 ? name : id, issue, (status & 8) != 0));
        }
        return result.OrderByDescending(r => r.Active).ToArray();
    }
}

static class SwitchRadio
{
    // No device is touched until an elevated user confirms a validated pair.
    public static async Task<bool> Execute(string from, string to, Func<Radio, Radio, Task<bool>> confirm,
        Func<Radio, Task<bool>> keep, Func<Radio[]> inventory, Func<string, string, Task> change)
    {
        var radios = inventory();
        var old = radios.SingleOrDefault(r => r.Id == from && r.Active);
        var next = radios.SingleOrDefault(r => r.Id == to && !r.Active);
        if (old == null || next == null || radios.Count(r => r.Active) != 1)
            throw new IOException("Bluetooth hardware changed. Reopen the receiver list.");
        if (!await confirm(old, next)) return false;
        async Task<bool> Started(Radio r)
        {
            for (int i = 0; i < 20; i++)
            {
                if (inventory().Any(x => x.Id == r.Id && x.Active)) return true;
                await Task.Delay(350);
            }
            return false;
        }
        bool accepted = false;
        try
        {
            await change("/disable-device", old.Id);
            if (!inventory().Any(x => x.Id == next.Id && x.Active))
            {
                // A radio reporting Code 31 may need a full disable/enable
                // after the first driver has released the Windows stack.
                if (next.Problem != 22) await change("/disable-device", next.Id);
                await change("/enable-device", next.Id);
            }
            if (!await Started(next)) throw new IOException("The requested Bluetooth adapter did not start.");
            accepted = await keep(next) && await Started(next);
            return accepted;
        }
        finally
        {
            if (!accepted && !inventory().Any(x => x.Id == old.Id && x.Active))
            {
                try { await change("/disable-device", next.Id); } catch { }
                try { await change("/enable-device", old.Id); }
                catch { throw new IOException("Windows could not restore " + old.Name + ". Re-enable it in Device Manager."); }
                if (!await Started(old)) throw new IOException("Check " + old.Name + " in Device Manager. Windows did not report it active.");
            }
        }
    }
    public static async Task Apply(string command, string id)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "pnputil.exe"))
        { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add(command);
        start.ArgumentList.Add(id);
        using var child = Process.Start(start) ?? throw new IOException("Could not start Windows Device Setup.");
        await child.WaitForExitAsync();
        if (child.ExitCode != 0) throw new IOException($"Windows could not switch radios (code {child.ExitCode}). Check Device Manager.");
    }
}
