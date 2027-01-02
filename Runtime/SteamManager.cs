using System;
using System.IO;
using Steamworks;
using UnityEngine;

namespace UnitySteamKit
{
    /// <summary>
    /// Steam 初始化与每帧回调泵。通过 AddComponent 挂载，不依赖场景序列化引用。
    /// 只负责真实 Steam 生命周期与身份读取，不包含任何本地联调假身份逻辑。
    /// </summary>
    public class SteamManager : MonoBehaviour
    {
        public static SteamManager Instance { get; private set; }

        public bool Initialized { get; private set; }

        private bool m_ShutdownDone;
        private bool m_SteamApiStarted;
        private bool m_IdentityOwned;
        private float m_NextRelayStatusCheck;
        private string m_LastRelayStatus;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        public bool InitSteam()
        {
            if (Initialized)
            {
                return true;
            }

            if (Instance == null)
            {
                Instance = this;
            }

            bool hasAppIdFile = HasLocalSteamAppIdFile();

            try
            {
                // 构建包直接双击 exe 启动时：
                // - 若 exe 旁已有 steam_appid.txt，直接 Init，不重拉（开发期 480 用这个方式）
                // - 开发期 AppId=480 不走 RestartAppIfNecessary（Spacewar 未安装会导致拉起失败并立即退出，表现为闪退）
                // - 正式 AppID 仍走标准 RestartAppIfNecessary，让 Steam 客户端接管启动
                if (!Application.isEditor && !hasAppIdFile && SteamKitConfig.AppId != 480 &&
                    SteamAPI.RestartAppIfNecessary(new AppId_t(SteamKitConfig.AppId)))
                {
                    Debug.LogWarning("[Steam] 正在通过 Steam 客户端重新启动游戏…");
                    Application.Quit();
                    return false;
                }
            }
            catch (DllNotFoundException)
            {
                Debug.LogError("[Steam] 找不到 steam_api64.dll，无法初始化 Steamworks。");
                return false;
            }
            catch (Exception e)
            {
                Debug.LogError("[Steam] RestartAppIfNecessary 异常：" + e);
                return false;
            }

            bool ok = false;
            try
            {
                ok = SteamAPI.Init();
            }
            catch (DllNotFoundException)
            {
                Debug.LogError("[Steam] 找不到 steam_api64.dll，请确认 Steamworks.NET 包已正确导入。");
            }
            catch (Exception e)
            {
                Debug.LogError("[Steam] SteamAPI.Init 异常：" + e);
            }

            if (!ok)
            {
                Debug.LogError("[Steam] SteamAPI.Init 失败：请先启动并登录 Steam 客户端；" +
                               "编辑器开发时工程根目录、构建包开发时 exe 旁需有 steam_appid.txt（内容为当前 AppID，开发期 480）。");
                return false;
            }

            Initialized = true;
            m_ShutdownDone = false;

            try
            {
                ulong steamId = SteamUser.GetSteamID().m_SteamID;
                string playerName = SteamFriends.GetPersonaName();
                PlayerIdentity.SetSteamIdentity(steamId, playerName);
                m_IdentityOwned = true;
            }
            catch (Exception e)
            {
                Debug.LogError("[Steam] 读取本地玩家信息失败：" + e);
            }

            try
            {
                // Host 与 Client 都需要初始化 Steam Datagram Relay 网络访问，否则真实 Steam P2P 可能无法建立
                SteamNetworkingUtils.InitRelayNetworkAccess();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Steam] InitRelayNetworkAccess 异常：" + e.Message);
            }

            Debug.Log($"[Steam] 初始化成功。AppId={SteamKitConfig.AppId}, SteamId={PlayerIdentity.LocalSteamId}, Name={PlayerIdentity.PlayerName}");

            // 放在 SteamAPI.Init 成功之后再置位：这样后续 Update/Shutdown 才会操作 SteamAPI
            m_SteamApiStarted = true;
            return true;
        }

        /// <summary>
        /// 用当前 Steam 账号重新写回统一身份（本地联调覆盖身份后、或身份被临时改写后调用）。
        /// 仅在 Steam 已初始化且真实身份由本管理器写入时生效。
        /// </summary>
        public bool RestoreIdentity()
        {
            if (!Initialized || !m_IdentityOwned)
            {
                return false;
            }

            try
            {
                ulong steamId = SteamUser.GetSteamID().m_SteamID;
                string playerName = SteamFriends.GetPersonaName();
                PlayerIdentity.SetSteamIdentity(steamId, playerName);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Steam] 恢复真实身份失败：" + e.Message);
                return false;
            }
        }

        private static bool HasLocalSteamAppIdFile()
        {
            try
            {
                if (File.Exists(Path.Combine(Directory.GetCurrentDirectory(), "steam_appid.txt")))
                {
                    return true;
                }
                string besideData = Path.Combine(Application.dataPath, "..", "steam_appid.txt");
                return File.Exists(besideData);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private void Update()
        {
            if (Initialized && m_SteamApiStarted)
            {
                SteamAPI.RunCallbacks();

                // 每秒检查一次 Steam Datagram Relay 可用性，状态变化时打印，便于排查 P2P rendezvous 超时
                if (Time.unscaledTime >= m_NextRelayStatusCheck)
                {
                    m_NextRelayStatusCheck = Time.unscaledTime + 1f;
                    LogRelayNetworkStatus();
                }
            }
        }

        private void LogRelayNetworkStatus()
        {
            try
            {
                SteamNetworkingUtils.GetRelayNetworkStatus(out SteamRelayNetworkStatus_t status);
                string line = $"[Steam] RelayStatus avail={status.m_eAvail}, networkConfig={status.m_eAvailNetworkConfig}, anyRelay={status.m_eAvailAnyRelay}, pingInProgress={status.m_bPingMeasurementInProgress}, msg={status.m_debugMsg}";
                if (line != m_LastRelayStatus)
                {
                    m_LastRelayStatus = line;
                    Debug.Log(line);
                }
            }
            catch (Exception e)
            {
                if (m_LastRelayStatus != "error")
                {
                    m_LastRelayStatus = "error";
                    Debug.LogWarning("[Steam] 获取 RelayStatus 失败：" + e.Message);
                }
            }
        }

        public void ShutdownSteam()
        {
            if (m_ShutdownDone)
            {
                return;
            }

            m_ShutdownDone = true;
            Initialized = false;

            if (m_SteamApiStarted)
            {
                m_SteamApiStarted = false;
                try
                {
                    SteamAPI.Shutdown();
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[Steam] Shutdown 异常：" + e.Message);
                }
            }

            // 只回收自己写入的真实身份，避免干扰本地联调假身份
            if (m_IdentityOwned)
            {
                m_IdentityOwned = false;
                PlayerIdentity.Reset();
            }
        }

        private void OnApplicationQuit()
        {
            ShutdownSteam();
        }

        private void OnDestroy()
        {
            ShutdownSteam();
            if (Instance == this)
            {
                Instance = null;
            }
        }
    }
}
