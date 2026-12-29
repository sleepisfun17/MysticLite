using HidSharp;
using MysticLite.Models;

namespace MysticLite.Hid;

/// <summary>ASRock Polychrome USB controller (VID 0x26CE, PID 0x01A2) backend.</summary>
public sealed class AsrockPolychromeUsbController : IBoardController
{
    public const int VendorId = 0x26CE;
    public const int ProductId = 0x01A2;

    public string Name => "ASRock B550 Steel Legend (Polychrome USB)";

    public IReadOnlyList<(ZoneId Id, string Label)> Zones { get; } =
    [
        (ZoneId.Onboard, "Onboard"),
        (ZoneId.Jrgb1, "RGB 1"),
        (ZoneId.JArgb1, "ARGB 1"),
        (ZoneId.JArgb2, "ARGB 2"),
        (ZoneId.Ram, "RAM")
    ];

    public static bool IsPresent() =>
        DeviceList.Local.GetHidDevices(VendorId, ProductId).Any();

    public bool Apply(AppConfig config, out string? error)
    {
        error = null;
        HidDevice? dev = DeviceList.Local.GetHidDevices(VendorId, ProductId).FirstOrDefault();
        if (dev is null)
        {
            error = $"ASRock Polychrome USB device (VID 0x{VendorId:X4}, PID 0x{ProductId:X4}) not found.";
            return false;
        }

        if (!dev.TryOpen(out HidStream? stream))
        {
            error = "Failed to open ASRock Polychrome USB device (access denied or in use).";
            return false;
        }

        using (stream)
        {
            stream.ReadTimeout = 200;
            stream.WriteTimeout = 200;
            try
            {
                if (config.SyncAllZones)
                {
                    ZoneConfig master = config.Zones[ZoneId.Onboard];
                    for (byte ch = 0; ch <= 7; ch++)
                    {
                        WriteAndDrain(stream, AsrockPolychromeEncoder.BuildSetModePacket(ch, master));
                    }
                }
                else
                {
                    WriteAndDrain(stream, AsrockPolychromeEncoder.BuildSetModePacket(AsrockPolychromeEncoder.ChannelOnboard, config.Zones[ZoneId.Onboard]));
                    WriteAndDrain(stream, AsrockPolychromeEncoder.BuildSetModePacket(AsrockPolychromeEncoder.ChannelIoCover, config.Zones[ZoneId.Onboard]));
                    WriteAndDrain(stream, AsrockPolychromeEncoder.BuildSetModePacket(AsrockPolychromeEncoder.ChannelPcb, config.Zones[ZoneId.Onboard]));
                    WriteAndDrain(stream, AsrockPolychromeEncoder.BuildSetModePacket(AsrockPolychromeEncoder.ChannelRgb1, config.Zones[ZoneId.Jrgb1]));
                    WriteAndDrain(stream, AsrockPolychromeEncoder.BuildSetModePacket(AsrockPolychromeEncoder.ChannelArgb1, config.Zones[ZoneId.JArgb1]));
                    WriteAndDrain(stream, AsrockPolychromeEncoder.BuildSetModePacket(AsrockPolychromeEncoder.ChannelArgb2, config.Zones[ZoneId.JArgb2]));
                }

                if (config.PersistToFlash)
                {
                    WriteAndDrain(stream, AsrockPolychromeEncoder.BuildSavePacket());
                }

                return true;
            }
            catch (Exception ex)
            {
                error = $"ASRock Polychrome write failed: {ex.Message}";
                return false;
            }
        }
    }

    private static void WriteAndDrain(HidStream stream, byte[] packet)
    {
        stream.Write(packet);
        try
        {
            byte[] ack = new byte[AsrockPolychromeEncoder.ReportLength];
            stream.Read(ack, 0, ack.Length);
        }
        catch (TimeoutException)
        {
            // Some firmware revisions do not ACK every write.
        }
    }

    public static void DumpDiagnostics(System.IO.TextWriter output)
    {
        output.WriteLine("ASRock Polychrome USB Diagnostic (VID 0x26CE, PID 0x01A2)");
        output.WriteLine(new string('=', 60));

        HidDevice? dev = DeviceList.Local.GetHidDevices(VendorId, ProductId).FirstOrDefault();
        if (dev is null)
        {
            output.WriteLine("Device not found.");
            return;
        }

        if (!dev.TryOpen(out HidStream? stream))
        {
            output.WriteLine("Failed to open device (access denied or in use).");
            return;
        }

        using (stream)
        {
            stream.ReadTimeout = 500;
            stream.WriteTimeout = 500;

            // Read-only query: send 0x00 (get firmware version) and read 65-byte response.
            TryQuery(output, stream, "Firmware (0x00)", [0x00, 0x00]);
            for (byte ch = 0; ch <= 6; ch++)
            {
                TryQuery(output, stream, $"ReadConfig ch=0x{ch:X2} (0x11)", [0x00, 0x11, 0x00, ch]);
            }
        }
    }

    private static void TryQuery(System.IO.TextWriter output, HidStream stream, string label, byte[] prefix)
    {
        byte[] tx = new byte[AsrockPolychromeEncoder.ReportLength];
        Array.Copy(prefix, tx, prefix.Length);
        try
        {
            stream.Write(tx);
            byte[] rx = new byte[AsrockPolychromeEncoder.ReportLength];
            int n = stream.Read(rx, 0, rx.Length);
            output.WriteLine($"{label}: read {n} bytes:");
            output.WriteLine("  " + BitConverter.ToString(rx, 0, Math.Min(n, 32)).Replace("-", " "));
        }
        catch (Exception ex)
        {
            output.WriteLine($"{label}: {ex.GetType().Name}: {ex.Message}");
        }
    }
}
