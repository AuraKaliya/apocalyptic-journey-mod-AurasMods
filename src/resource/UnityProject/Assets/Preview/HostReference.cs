#if UNITY_EDITOR
using System.IO;
using UnityEngine;

namespace Aura.Gui.Preview
{
    // Keep the editor on a reviewed build. These files are optional on contributors' machines.
    public static class HostReference
    {
        public const string Build="27493125";
        public static string Assets=>Path.GetFullPath(Path.Combine(Application.dataPath,
            "../../../../开发参考资料/资源解包",Build,"导出/ExportedProject/Assets"));
    }
}
#endif
