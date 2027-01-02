using System;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

namespace UnitySteamKit
{
    /// <summary>
    /// 仅开发期使用的本地联机调试入口（同机双 Editor / ParrelSync）：
    /// 1) 为当前进程生成独立假账号并写入 PlayerIdentity；
    /// 2) 把 NGO NetworkManager 的传输切换到本机 UnityTransport(127.0.0.1)。
    /// 真实 Steam 联机流程不读取也不依赖该类。
    /// </summary>
    public static class LocalDevMode
    {
        public static bool Enabled { get; private set; }
        public static ushort Port { get; private set; }
        public static UnityTransport LocalTransport { get; private set; }

        /// <summary>
        /// 启用本地联调：写入假身份并切换 NetworkConfig 传输到本机回环地址。
        /// </summary>
        public static UnityTransport Enable(NetworkManager networkManager, ushort? port = null)
        {
            ushort targetPort = port ?? SteamKitConfig.LocalDevPort;
            Port = targetPort;

            if (!Enabled)
            {
                Enabled = true;

                ulong mockId = CreateMockSteamId();
                string mockName = SteamKitConfig.LocalDevNamePrefix + (mockId % 10000).ToString("D4");
                PlayerIdentity.SetDevIdentity(mockId, mockName);

                Debug.Log($"[DevLocal] 本地联调模式已启用：MockSteamId={mockId}, Name={mockName}, Port={targetPort}");
            }

            return EnsureTransport(networkManager);
        }

        /// <summary>
        /// 确保本地回环传输已挂载并写入当前 NetworkConfig（StartHost / StartClient 前可重复调用）。
        /// </summary>
        public static UnityTransport EnsureTransport(NetworkManager networkManager)
        {
            if (networkManager == null)
            {
                Debug.LogWarning("[DevLocal] NetworkManager 为空，无法启用本地传输。");
                return null;
            }

            if (networkManager.NetworkConfig == null)
            {
                networkManager.NetworkConfig = new NetworkConfig();
            }

            if (LocalTransport == null || LocalTransport.gameObject != networkManager.gameObject)
            {
                LocalTransport = networkManager.GetComponent<UnityTransport>();
                if (LocalTransport == null)
                {
                    LocalTransport = networkManager.gameObject.AddComponent<UnityTransport>();
                }
            }

            LocalTransport.SetConnectionData("127.0.0.1", Port);
            networkManager.NetworkConfig.NetworkTransport = LocalTransport;
            return LocalTransport;
        }

        public static void Disable()
        {
            bool wasEnabled = Enabled;
            Enabled = false;
            LocalTransport = null;

            // 本地联调会覆盖统一身份，退出联调时若 Steam 真实身份仍有效则恢复
            if (wasEnabled && SteamManager.Instance != null)
            {
                SteamManager.Instance.RestoreIdentity();
            }
        }

        private static ulong CreateMockSteamId()
        {
            ulong id = 0;
            try
            {
                byte[] bytes = Guid.NewGuid().ToByteArray();
                id = BitConverter.ToUInt64(bytes, 0);
            }
            catch (Exception)
            {
                // ignored
            }
            if (id == 0)
            {
                id = (ulong)(DateTime.UtcNow.Ticks ^ 0x5A5A5A5A);
            }
            return id;
        }
    }
}
