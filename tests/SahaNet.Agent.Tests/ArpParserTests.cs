using SahaNet.Agent.Discovery;

namespace SahaNet.Agent.Tests;

public class ArpParserTests
{
    private const string LinuxSample = """
        IP address       HW type     Flags       HW address            Mask     Device
        10.1.0.1         0x1         0x2         AA:BB:CC:00:00:01     *        eth0
        10.1.0.9         0x1         0x0         00:00:00:00:00:00     *        eth0
        10.1.0.20        0x1         0x2         aa:bb:cc:00:00:20     *        eth0
        """;

    private const string WindowsEnglish = """

        Interface: 192.168.1.20 --- 0x7
          Internet Address      Physical Address      Type
          192.168.1.1           AA-BB-CC-DD-EE-01     dynamic
          192.168.1.34          aa-bb-cc-dd-ee-34     dynamic
          192.168.1.255         ff-ff-ff-ff-ff-ff     static
          224.0.0.22            01-00-5e-00-00-16     static

        Interface: 10.0.0.5 --- 0xb
          Internet Address      Physical Address      Type
          10.0.0.1              00-11-22-33-44-55     dynamic
        """;

    private const string WindowsTurkish = """

        Arabirim: 192.168.1.20 --- 0x7
          Internet Adresi       Fiziksel Adres        Tür
          192.168.1.1           aa-bb-cc-dd-ee-01     dinamik
          192.168.1.34          aa-bb-cc-dd-ee-34     dinamik
          192.168.1.255         ff-ff-ff-ff-ff-ff     statik
          239.255.255.250       01-00-5e-7f-ff-fa     statik
        """;

    [Fact]
    public void Linux_skips_incomplete_entries_and_normalizes_mac()
    {
        var r = ArpParser.ParseLinux(LinuxSample);
        Assert.Equal(2, r.Count);
        Assert.Equal(new ArpEntry("10.1.0.1", "aa:bb:cc:00:00:01"), r[0]);
        Assert.Equal("10.1.0.20", r[1].Ip);
    }

    [Fact]
    public void Windows_english_output_is_parsed()
    {
        var r = ArpParser.ParseWindows(WindowsEnglish);
        Assert.Equal(5, r.Count);
        Assert.Equal(new ArpEntry("192.168.1.1", "aa:bb:cc:dd:ee:01"), r[0]);
        Assert.Contains(new ArpEntry("10.0.0.1", "00:11:22:33:44:55"), r);
    }

    [Fact]
    public void Windows_turkish_output_is_parsed_without_locale_dependence()
    {
        var r = ArpParser.ParseWindows(WindowsTurkish);
        Assert.Equal(4, r.Count);
        Assert.Equal(new ArpEntry("192.168.1.34", "aa:bb:cc:dd:ee:34"), r[1]);
    }

    [Fact]
    public void Garbage_input_gives_no_entries()
    {
        Assert.Empty(ArpParser.ParseWindows("ARP girdisi bulunamadı."));
        Assert.Empty(ArpParser.ParseLinux(""));
    }
}
