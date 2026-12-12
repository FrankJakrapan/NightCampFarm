using System.Runtime.InteropServices;

namespace NightCamp.Cdp;

/// <summary>การ์ดจอหนึ่งตัวในเครื่อง · Id คงที่ข้ามการเปิดเครื่อง (ผู้ผลิต:รุ่น) · Luid เปลี่ยนทุกครั้งที่เปิดเครื่อง ห้ามบันทึก</summary>
public sealed record Gpu(string Id, string Name, string Luid, ulong VideoMemory, bool Discrete);

/// <summary>รายชื่อการ์ดจอจาก DXGI และตัวเลือกที่ผู้ใช้ตั้งไว้ (AppSettings.BrowserGpu)</summary>
public static class GpuList
{
    /// <summary>ค่าตัวเลือก "ให้ Windows เลือกเอง"</summary>
    public const string Auto = "auto";

    const uint SoftwareFlag = 2; // DXGI_ADAPTER_FLAG_SOFTWARE

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct AdapterDesc
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Name;
        public uint Vendor, Device, SubSys, Revision;
        public nuint VideoMemory, SystemMemory, SharedMemory;
        public uint LuidLow;
        public int LuidHigh;
        public uint Flags;
    }

    [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(in Guid riid, out nint factory);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int EnumAdapters1(nint self, uint index, out nint adapter);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetDesc1(nint self, out AdapterDesc desc);

    static T Method<T>(nint com, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(com), slot * nint.Size));

    /// <summary>การ์ดจอจริงทุกตัวในเครื่อง (ไม่รวมตัวจำลองของ Windows) · อ่านไม่ได้ = รายการว่าง</summary>
    public static List<Gpu> Read()
    {
        var found = new List<AdapterDesc>();
        nint factory = 0;
        try
        {
            if (CreateDXGIFactory1(new Guid("770aae78-f26f-4dba-a829-253c83d1b387"), out factory) < 0) return [];
            var next = Method<EnumAdapters1>(factory, 12);
            for (uint i = 0; next(factory, i, out var adapter) >= 0; i++)
            {
                try { if (Method<GetDesc1>(adapter, 10)(adapter, out var d) >= 0 && (d.Flags & SoftwareFlag) == 0) found.Add(d); }
                finally { Marshal.Release(adapter); }
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return []; }
        finally { if (factory != 0) Marshal.Release(factory); }

        // การ์ดแยก = มีหลายตัวและตัวนี้แรมจอมากสุด (ออนบอร์ดจองแรมจอของตัวเองแค่นิดเดียว)
        var distinct = found.DistinctBy(d => (d.LuidHigh, d.LuidLow)).ToList();
        ulong most = distinct.Count > 1 ? distinct.Max(d => (ulong)d.VideoMemory) : ulong.MaxValue;
        var list = new List<Gpu>();
        foreach (var d in distinct)
        {
            var id = $"{d.Vendor:X4}:{d.Device:X4}";
            int same = list.Count(g => g.Id.StartsWith(id, StringComparison.Ordinal));
            list.Add(new Gpu(same == 0 ? id : $"{id}#{same + 1}", d.Name.Trim(), $"{d.LuidHigh},{d.LuidLow}", d.VideoMemory, d.VideoMemory == most));
        }
        return list;
    }

    /// <summary>
    /// การ์ดจอที่จะใช้เปิดเบราว์เซอร์ · null = ให้ Windows เลือก
    /// ยังไม่เคยเลือก (ว่าง) หรือการ์ดที่เลือกไว้ไม่อยู่แล้ว = การ์ดแยก ถ้ามี
    /// </summary>
    public static Gpu? Resolve(IReadOnlyList<Gpu> gpus, string? choice) =>
        choice == Auto ? null
        : gpus.FirstOrDefault(g => g.Id == choice) ?? gpus.FirstOrDefault(g => g.Discrete);
}
