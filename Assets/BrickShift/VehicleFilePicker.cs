using System;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System.Runtime.InteropServices;
using System.Text;
#endif

namespace BrickShift
{
    internal static class VehicleFilePicker
    {
        internal static string Open()
        {
#if UNITY_EDITOR
            return UnityEditor.EditorUtility.OpenFilePanelWithFilters("Импорт модели LDraw", "",
                new[] { "Модели LDraw", "ldr,mpd" });
#elif UNITY_STANDALONE_WIN
            var path = new StringBuilder(2048);
            var data = new OpenFilename
            {
                structSize = Marshal.SizeOf<OpenFilename>(),
                owner = GetActiveWindow(),
                filter = "Модели LDraw (*.ldr;*.mpd)\0*.ldr;*.mpd\0\0",
                filterIndex = 1,
                file = path,
                maxFile = path.Capacity,
                title = "Импорт модели LDraw",
                flags = 0x00001000 | 0x00000800 | 0x00080000 | 0x00000008
            };
            return GetOpenFileName(ref data) ? path.ToString() : null;
#else
            return null;
#endif
        }

        internal static bool Available
        {
            get
            {
#if UNITY_EDITOR || UNITY_STANDALONE_WIN
                return true;
#else
                return false;
#endif
            }
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct OpenFilename
        {
            public int structSize;
            public IntPtr owner, instance;
            public string filter, customFilter;
            public int maxCustomFilter, filterIndex;
            public StringBuilder file;
            public int maxFile;
            public string fileTitle;
            public int maxFileTitle;
            public string initialDirectory, title;
            public int flags;
            public short fileOffset, fileExtension;
            public string defaultExtension;
            public IntPtr customData, hook;
            public string templateName;
            public IntPtr reserved;
            public int reservedFlags, extendedFlags;
        }

        [DllImport("comdlg32.dll", EntryPoint = "GetOpenFileNameW", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetOpenFileName(ref OpenFilename data);

        [DllImport("user32.dll")]
        static extern IntPtr GetActiveWindow();
#endif
    }
}
