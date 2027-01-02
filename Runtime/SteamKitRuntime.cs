using UnityEngine;

namespace UnitySteamKit
{
    /// <summary>
    /// Steam 会话 + Lobby 的统一启动引导：
    /// 创建 DontDestroyOnLoad 宿主并挂载 SteamManager / LobbyManager，初始化 Lobby 并调用 SteamAPI.Init。
    /// 可重复调用（幂等）：Steam 初始化失败后再次调用会重试，LobbyManager 事件只注册一次。
    /// </summary>
    public static class SteamKitRuntime
    {
        public static SteamManager Steam { get; private set; }
        public static LobbyManager Lobby { get; private set; }

        public static bool IsSteamInitialized
        {
            get { return Steam != null && Steam.Initialized; }
        }

        /// <summary>
        /// 确保 Steam 与 Lobby 服务已创建并尝试初始化 Steam。返回 Steam 是否初始化成功。
        /// 即使 Steam 初始化失败，Lobby 对象也已就绪，可随时重试。
        /// </summary>
        public static bool EnsureStarted()
        {
            EnsureHost();

            if (Lobby != null)
            {
                Lobby.Initialize();
            }

            return Steam != null && Steam.InitSteam();
        }

        private static void EnsureHost()
        {
            if (Steam == null)
            {
                Steam = SteamManager.Instance;
            }

            if (Steam != null)
            {
                if (Lobby == null)
                {
                    Lobby = Steam.GetComponent<LobbyManager>();
                }
                if (Lobby == null)
                {
                    Lobby = Steam.gameObject.AddComponent<LobbyManager>();
                }
                return;
            }

            GameObject host = new GameObject("SteamKitRuntime");
            Object.DontDestroyOnLoad(host);
            Steam = host.AddComponent<SteamManager>();
            Lobby = host.AddComponent<LobbyManager>();
        }
    }
}
