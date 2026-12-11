using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ScreenLingo {
    // Windows Extended Linguistic Services (ELS), built-in offline language detector.
    internal static class ElsLanguage {
        [StructLayout(LayoutKind.Sequential)]
        struct EnumOptions {
            public UIntPtr Size;
            public IntPtr Category,InputLanguage,OutputLanguage,InputScript,OutputScript,InputType,OutputType,Guid;
            public uint Flags;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Bag {
            public UIntPtr Size; public IntPtr Ranges; public uint Count;
            public IntPtr ServiceData; public uint ServiceSize;
            public IntPtr CallerData; public uint CallerSize; public IntPtr Context;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Range {
            public uint Start,End; public IntPtr Description; public uint DescriptionLength;
            public IntPtr Data; public uint Bytes; public IntPtr Type,Actions; public uint ActionCount; public IntPtr ActionNames;
        }
        sealed class Services : SafeHandleZeroOrMinusOneIsInvalid {
            public Services() : base(true) {}
            protected override bool ReleaseHandle() { return MappingFreeServices(handle) >= 0; }
        }
        [DllImport("elscore.dll")] static extern int MappingGetServices(ref EnumOptions options,out Services services,out uint count);
        [DllImport("elscore.dll")] static extern int MappingFreeServices(IntPtr services);
        [DllImport("elscore.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int MappingRecognizeText(Services service,string text,uint length,uint index,IntPtr options,ref Bag bag);
        [DllImport("elscore.dll")] static extern int MappingFreePropertyBag(ref Bag bag);
        static readonly Lazy<Services> detector = new Lazy<Services>(Open);
        static Services Open() {
            var guid = new Guid("CF7E00B1-909B-4D95-A8F4-611F7C377702").ToByteArray();
            var pin = GCHandle.Alloc(guid,GCHandleType.Pinned);
            try {
                var options = new EnumOptions { Size = (UIntPtr)Marshal.SizeOf(typeof(EnumOptions)), Guid = pin.AddrOfPinnedObject() };
                Services service; uint count;
                if (MappingGetServices(ref options,out service,out count) >= 0 && count > 0) return service;
                if (service != null) service.Dispose();
                return null;
            } finally { pin.Free(); }
        }
        public static string Detect(string text,string shortLabelHint) {
            var service = detector.Value;
            if (text.Length == 0 || service == null) return "";
            var bag = new Bag { Size = (UIntPtr)Marshal.SizeOf(typeof(Bag)) };
            if (MappingRecognizeText(service,text,(uint)text.Length,0,IntPtr.Zero,ref bag) < 0) return "";
            try {
                if (bag.Count != 1 || bag.Ranges == IntPtr.Zero) return "";
                var range = (Range)Marshal.PtrToStructure(bag.Ranges,typeof(Range));
                if (range.Bytes < 4 || range.Data == IntPtr.Zero) return "";
                string names = Marshal.PtrToStringUni(range.Data,(int)(range.Bytes/2));
                var candidates = names.Split(new[]{'\0'},StringSplitOptions.RemoveEmptyEntries);
                if (shortLabelHint != null) {
                    for (int i=0;i<Math.Min(3,candidates.Length);i++)
                        if (candidates[i].Split('-')[0].Equals(shortLabelHint,StringComparison.OrdinalIgnoreCase)) return shortLabelHint;
                }
                if (candidates.Length == 0 || candidates.Length > 1 && text.Length < 16) return "";
                return candidates[0].Split('-')[0].ToLowerInvariant();
            } finally { MappingFreePropertyBag(ref bag); }
        }
    }
}
