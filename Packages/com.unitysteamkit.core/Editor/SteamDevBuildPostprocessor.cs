using System.IO;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEngine;

namespace UnitySteamKit.EditorTools
{
    /// <summary>
    /// 构建后自动把项目根目录的 steam_appid.txt 复制到构建目录。
    /// 仅当项目根目录存在该文件时复制；正式发布包应删除该文件且使用自有 AppID。
    /// </summary>
    public static class SteamDevBuildPostprocessor
    {
        [PostProcessBuild(1000)]
        public static void OnPostprocessBuild(BuildTarget target, string pathToBuiltProject)
        {
            string buildDir = Path.GetDirectoryName(pathToBuiltProject);
            if (string.IsNullOrEmpty(buildDir))
            {
                return;
            }

            string source = Path.Combine(Application.dataPath, "..", "steam_appid.txt");
            if (!File.Exists(source))
            {
                if (SteamKitConfig.AppId == 480)
                {
                    Debug.LogWarning("[Steam] 未找到项目根目录 steam_appid.txt，开发构建双击 exe 将无法初始化 Steam。");
                }
                return;
            }

            string destination = Path.Combine(buildDir, "steam_appid.txt");
            File.Copy(source, destination, true);
            Debug.Log("[Steam] 构建已复制 steam_appid.txt 到：" + destination);
        }
    }
}
