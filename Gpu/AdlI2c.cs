using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace MysticLite.Gpu;

/// <summary>
/// Minimal AMD ADL (atiadlxx.dll, ships with the Radeon driver) wrapper for the GPU's OEM I2C line.
/// Same call pattern as OpenRGB's i2c_smbus_amdadl (iLine=1, iSpeed=100, iAddress=addr&lt;&lt;1, register passed as iOffset).
/// </summary>
public sealed class AdlI2c : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct AdlI2cRequest
    {
        public int iSize, iLine, iAddress, iOffset, iAction, iSpeed, iDataSize;
        public IntPtr pcData;
    }

    public sealed record Adapter(int Index, int Bus, int VendorId, string Name, string Pnp)
    {
        public int SubsystemDevice => ParseHex(Pnp, "SUBSYS_", 0);
        public int SubsystemVendor => ParseHex(Pnp, "SUBSYS_", 4);
        public int Device => ParseHex(Pnp, "DEV_", 0);

        private static int ParseHex(string s, string key, int skip)
        {
            int i = s.IndexOf(key, StringComparison.OrdinalIgnoreCase);
            if (i < 0 || i + key.Length + skip + 4 > s.Length) return -1;
            return int.TryParse(s.AsSpan(i + key.Length + skip, 4), System.Globalization.NumberStyles.HexNumber, null, out int v) ? v : -1;
        }
    }

    private delegate IntPtr MallocCallback(int size);
    private delegate int Create(MallocCallback cb, int enumConnected, out IntPtr ctx);
    private delegate int Destroy(IntPtr ctx);
    private delegate int NumberOfAdapters(IntPtr ctx, out int n);
    private delegate int AdapterInfoGet(IntPtr ctx, IntPtr buf, int size);
    private delegate int WriteAndRead(IntPtr ctx, int adapterIndex, ref AdlI2cRequest req);

    private const int AdapterInfoSize = 1572; // AdapterInfo on Windows (see adl_structures.h)
    // Static delegate kept rooted for the lifetime of the process so native ADL never calls a GC'd callback.
    private static readonly MallocCallback StaticMalloc = static size => Marshal.AllocHGlobal(size);
    private readonly IntPtr _lib;
    private readonly IntPtr _ctx;
    private readonly Destroy _destroy;
    private readonly NumberOfAdapters _number;
    private readonly AdapterInfoGet _infoGet;
    private readonly WriteAndRead _i2c;

    private AdlI2c(IntPtr lib, IntPtr ctx, Destroy destroy, NumberOfAdapters number, AdapterInfoGet info, WriteAndRead i2c)
    {
        _lib = lib; _ctx = ctx; _destroy = destroy; _number = number; _infoGet = info; _i2c = i2c;
    }

    public static AdlI2c? Open(out string? error)
    {
        error = null;
        if (!NativeLibrary.TryLoad("atiadlxx.dll", out IntPtr lib)) { error = "atiadlxx.dll not found (no AMD driver?)."; return null; }
        try
        {
            T Fn<T>(string name) where T : Delegate =>
                Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(lib, name));
            var create = Fn<Create>("ADL2_Main_Control_Create");
            var destroy = Fn<Destroy>("ADL2_Main_Control_Destroy");
            var number = Fn<NumberOfAdapters>("ADL2_Adapter_NumberOfAdapters_Get");
            var info = Fn<AdapterInfoGet>("ADL2_Adapter_AdapterInfo_Get");
            var i2c = Fn<WriteAndRead>("ADL2_Display_WriteAndReadI2C");

            int rc = create(StaticMalloc, 1, out IntPtr ctx);
            if (rc != 0) { error = $"ADL2_Main_Control_Create failed ({rc})."; NativeLibrary.Free(lib); return null; }
            return new AdlI2c(lib, ctx, destroy, number, info, i2c);
        }
        catch (Exception ex)
        {
            error = "ADL load failed: " + ex.Message;
            NativeLibrary.Free(lib);
            return null;
        }
    }

    public List<Adapter> GetAdapters()
    {
        var list = new List<Adapter>();
        if (_number(_ctx, out int n) != 0 || n <= 0) return list;
        IntPtr buf = Marshal.AllocHGlobal(n * AdapterInfoSize);
        try
        {
            for (int i = 0; i < n * AdapterInfoSize; i++) Marshal.WriteByte(buf, i, 0);
            if (_infoGet(_ctx, buf, n * AdapterInfoSize) != 0) return list;
            for (int i = 0; i < n; i++)
            {
                IntPtr p = buf + i * AdapterInfoSize;
                int index = Marshal.ReadInt32(p, 4);
                int bus = Marshal.ReadInt32(p, 264);
                int vendor = Marshal.ReadInt32(p, 276);
                string name = Ansi(p + 280, 256);
                string pnp = Ansi(p + 280 + 256 + 256 + 4 + 4 + 256 + 256, 256);
                list.Add(new Adapter(index, bus, vendor, name, pnp));
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
        return list;
    }

    private static string Ansi(IntPtr p, int max)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < max; i++)
        {
            byte b = Marshal.ReadByte(p, i);
            if (b == 0) break;
            sb.Append((char)b);
        }
        return sb.ToString();
    }

    /// <summary>READ-ONLY: SMBus-style block read (register passed as the I2C offset). Returns the ADL return code.</summary>
    public int ReadBlock(int adapterIndex, byte addr7, byte reg, byte[] data)
    {
        IntPtr buf = Marshal.AllocHGlobal(data.Length);
        try
        {
            var req = new AdlI2cRequest
            {
                iSize = Marshal.SizeOf<AdlI2cRequest>(), iLine = 1, iSpeed = 100,
                iAddress = addr7 << 1, iOffset = reg, iAction = 1 /* READ */, iDataSize = data.Length, pcData = buf
            };
            int rc = _i2c(_ctx, adapterIndex, ref req);
            if (rc == 0) Marshal.Copy(buf, data, 0, data.Length);
            return rc;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    /// <summary>
    /// Block write to the Red Devil RGB controller. Hard-locked: only address 0x22 and the whitelisted RGB registers,
    /// 3 data bytes, so nothing else on the GPU's I2C bus (display/VRM chips) can ever be written.
    /// </summary>
    public int WriteBlock(int adapterIndex, byte addr7, byte reg, byte[] data)
    {
        if (addr7 != RedDevilEncoding.I2cAddress || !RedDevilEncoding.IsWritableRegister(reg) || data.Length != 3)
            throw new InvalidOperationException($"Refusing GPU I2C write to 0x{addr7:X2} reg 0x{reg:X2}.");
        IntPtr buf = Marshal.AllocHGlobal(4);
        try
        {
            Marshal.WriteByte(buf, 0, reg);
            Marshal.Copy(data, 0, buf + 1, 3);
            var req = new AdlI2cRequest
            {
                iSize = Marshal.SizeOf<AdlI2cRequest>(), iLine = 1, iSpeed = 100,
                iAddress = addr7 << 1, iOffset = 0, iAction = 2 /* WRITE */, iDataSize = 4, pcData = buf
            };
            return _i2c(_ctx, adapterIndex, ref req);
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    public void Dispose()
    {
        if (_ctx != IntPtr.Zero) _destroy(_ctx);
        NativeLibrary.Free(_lib);
    }

    /// <summary>--dump-gpu: lists adapters and READS the Red Devil RGB controller registers at 0x22. Never writes.</summary>
    public static void DumpDiagnostics(TextWriter w)
    {
        w.WriteLine("GPU ADL I2C probe (read-only)");
        using AdlI2c? adl = Open(out string? err);
        if (adl is null) { w.WriteLine(err); return; }
        var adapters = adl.GetAdapters();
        w.WriteLine($"Adapters reported by ADL: {adapters.Count}");
        foreach (var a in adapters)
            w.WriteLine($"  index={a.Index} bus={a.Bus} vendor={a.VendorId} name='{a.Name}' pnp='{a.Pnp}'");

        // One adapter per bus, AMD only (same de-duplication OpenRGB uses).
        var seen = new HashSet<int>();
        foreach (var a in adapters.Where(x => x.Pnp.Contains("VEN_1002", StringComparison.OrdinalIgnoreCase) && seen.Add(x.Bus)))
        {
            w.WriteLine($"Probing adapter index {a.Index} (bus {a.Bus}), subsystem {a.SubsystemVendor:X4}:{a.SubsystemDevice:X4}");
            foreach (var (reg, label) in new (byte, string)[] { (0x82, "MAGIC"), (0x81, "MODE"), (0x84, "SYNC"), (0x90, "RGB led0"), (0x91, "RGB led1") })
            {
                var d = new byte[3];
                int rc = adl.ReadBlock(a.Index, 0x22, reg, d);
                w.WriteLine($"  read 0x22 reg 0x{reg:X2} ({label}): rc={rc} data={(rc == 0 ? BitConverter.ToString(d) : "-")}");
                Thread.Sleep(50);
            }
        }
        w.WriteLine("Expected on a Red Devil: MAGIC = 01-05-00 or 01-32-00.");
    }
}
