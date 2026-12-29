using System;
using System.Collections.Generic;
using System.Reflection;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnitySteamKit;

namespace LBKUnitySteamKit.Demo
{
    public struct DemoPlayerSnapshot
    {
        public ulong SteamId;
        public string Name;
        public Vector2 Position;
    }

    /// <summary>
    /// 示例联机层：
    /// - Host 权威收集所有玩家 2D 位置并广播快照；
    /// - 客户端只发送自己的位置，不直接互连；
    /// - 本地联调使用 UnitySteamKit.LocalDevMode（UnityTransport 127.0.0.1）；
    /// - 真实 Steam 使用 SteamNetworkingSocketsTransport。
    /// </summary>
    public class Demo2DNetwork : MonoBehaviour
    {
        private const string MsgHello = "demo_hello";
        private const string MsgState = "demo_state";
        private const string MsgSnapshot = "demo_snapshot";
        private const float SendInterval = 0.05f;

        public static Demo2DNetwork Instance { get; private set; }

        public Func<Vector2> LocalPositionProvider;

        public bool IsListening => m_Manager != null && m_Manager.IsListening;
        public bool IsHost => m_Manager != null && m_Manager.IsHost;
        public bool UsingLocalDev => LocalDevMode.Enabled;
        public bool SteamTransportAvailable => m_SteamTransport != null;

        private readonly List<DemoPlayerSnapshot> m_Snapshots = new List<DemoPlayerSnapshot>();
        public IReadOnlyList<DemoPlayerSnapshot> Snapshots => m_Snapshots;

        private NetworkManager m_Manager;
        private NetworkTransport m_SteamTransport;
        private FieldInfo m_ConnectToSteamIdField;

        private readonly Dictionary<ulong, DemoPlayerSnapshot> m_HostStates = new Dictionary<ulong, DemoPlayerSnapshot>();
        private readonly Dictionary<ulong, ulong> m_SteamIdByClientId = new Dictionary<ulong, ulong>();
        private readonly List<ulong> m_SendTargets = new List<ulong>();

        private float m_StateTimer;
        private float m_SnapshotTimer;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
        }

        private void OnDestroy()
        {
            if (m_Manager != null)
            {
                m_Manager.OnClientConnectedCallback -= HandleClientConnected;
                m_Manager.OnClientDisconnectCallback -= HandleClientDisconnected;
                m_Manager.OnTransportFailure -= HandleTransportFailure;
            }
            if (Instance == this)
            {
                Instance = null;
            }
        }

        public void EnsureNetworkManager()
        {
            if (m_Manager != null)
            {
                return;
            }

            GameObject go = new GameObject("DemoNetworkManager");
            DontDestroyOnLoad(go);
            m_Manager = go.AddComponent<NetworkManager>();
            m_SteamTransport = TryCreateSteamTransport(go, out m_ConnectToSteamIdField);

            if (m_Manager.NetworkConfig == null)
            {
                m_Manager.NetworkConfig = new NetworkConfig();
            }
            if (m_SteamTransport != null)
            {
                m_Manager.NetworkConfig.NetworkTransport = m_SteamTransport;
            }
            else
            {
                Debug.LogWarning("[Demo] 未找到社区 Steam Transport 包（com.community.netcode.transport.steamnetworkingsockets），" +
                                 "Steam 房间连接不可用，仍可使用本地联调。");
            }
            m_Manager.NetworkConfig.EnableSceneManagement = false;
            m_Manager.NetworkConfig.ConnectionApproval = false;

            m_Manager.OnClientConnectedCallback += HandleClientConnected;
            m_Manager.OnClientDisconnectCallback += HandleClientDisconnected;
            m_Manager.OnTransportFailure += HandleTransportFailure;
        }

        public bool StartLocalHost(ushort port)
        {
            if (!PrepareSession(true, port, false))
            {
                return false;
            }
            return FinishStart(true);
        }

        public bool StartLocalClient(ushort port)
        {
            if (!PrepareSession(true, port, false))
            {
                return false;
            }
            return FinishStart(false);
        }

        public bool StartSteamHost()
        {
            if (!PrepareSession(false, 0, true))
            {
                return false;
            }
            return FinishStart(true);
        }

        public bool StartSteamClient(ulong hostSteamId)
        {
            if (hostSteamId == 0)
            {
                Debug.LogError("[Demo] Host SteamId 无效");
                return false;
            }
            if (!PrepareSession(false, 0, false))
            {
                return false;
            }
            if (m_ConnectToSteamIdField != null)
            {
                m_ConnectToSteamIdField.SetValue(m_SteamTransport, hostSteamId);
            }
            return FinishStart(false);
        }

        private static NetworkTransport TryCreateSteamTransport(GameObject host, out FieldInfo connectToSteamIdField)
        {
            connectToSteamIdField = null;
            Type type = Type.GetType(
                "Netcode.Transports.SteamNetworkingSocketsTransport, com.community.netcode.transport.steamnetworkingsockets");
            if (type == null || !typeof(NetworkTransport).IsAssignableFrom(type))
            {
                return null;
            }

            Component comp = host.AddComponent(type);
            connectToSteamIdField = type.GetField("ConnectToSteamID", BindingFlags.Public | BindingFlags.Instance);
            return comp as NetworkTransport;
        }

        public void StopNetwork()
        {
            if (m_Manager != null && m_Manager.IsListening)
            {
                try
                {
                    m_Manager.Shutdown();
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[Demo] Shutdown 异常：" + e.Message);
                }
            }

            m_Snapshots.Clear();
            m_HostStates.Clear();
            m_SteamIdByClientId.Clear();
            m_StateTimer = 0f;
            m_SnapshotTimer = 0f;

            if (LocalDevMode.Enabled)
            {
                LocalDevMode.Disable();
            }
        }

        private bool PrepareSession(bool localDev, ushort localPort, bool isSteamHost)
        {
            EnsureNetworkManager();
            if (m_Manager.IsListening)
            {
                Debug.LogWarning("[Demo] 已有联机会话");
                return false;
            }
            if (PlayerIdentity.LocalSteamId == 0)
            {
                Debug.LogError("[Demo] 本地玩家身份无效（SteamId=0）");
                return false;
            }

            m_Snapshots.Clear();
            m_HostStates.Clear();
            m_SteamIdByClientId.Clear();
            m_StateTimer = 0f;
            m_SnapshotTimer = 0f;

            if (localDev)
            {
                LocalDevMode.Enable(m_Manager, localPort);
                LocalDevMode.EnsureTransport(m_Manager);
            }
            else
            {
                if (m_SteamTransport == null)
                {
                    Debug.LogError("[Demo] 未安装社区 Steam Transport 包，无法使用 Steam 直接连接；" +
                                   "请安装 com.community.netcode.transport.steamnetworkingsockets 或改用本地联调。");
                    return false;
                }
                LocalDevMode.Disable();
                m_Manager.NetworkConfig.NetworkTransport = m_SteamTransport;
                if (isSteamHost && m_ConnectToSteamIdField != null)
                {
                    m_ConnectToSteamIdField.SetValue(m_SteamTransport, PlayerIdentity.LocalSteamId);
                }
            }

            return true;
        }

        private bool FinishStart(bool isHost)
        {
            bool ok = isHost ? m_Manager.StartHost() : m_Manager.StartClient();
            if (!ok)
            {
                Debug.LogError("[Demo] 启动 " + (isHost ? "Host" : "Client") + " 失败");
                return false;
            }

            RegisterMessageHandlers();

            if (isHost)
            {
                m_HostStates[PlayerIdentity.LocalSteamId] = new DemoPlayerSnapshot
                {
                    SteamId = PlayerIdentity.LocalSteamId,
                    Name = PlayerIdentity.PlayerName,
                    Position = LocalPositionProvider != null ? LocalPositionProvider() : Vector2.zero
                };
            }

            Debug.Log("[Demo] 已启动 " + (isHost ? "Host" : "Client") + "，本地身份 " + PlayerIdentity.PlayerName + " (" + PlayerIdentity.LocalSteamId + ")");
            return true;
        }

        private void RegisterMessageHandlers()
        {
            CustomMessagingManager cmm = m_Manager != null ? m_Manager.CustomMessagingManager : null;
            if (cmm == null)
            {
                Debug.LogError("[Demo] CustomMessagingManager 不可用");
                return;
            }

            cmm.RegisterNamedMessageHandler(MsgHello, HandleHelloMessage);
            cmm.RegisterNamedMessageHandler(MsgState, HandleStateMessage);
            cmm.RegisterNamedMessageHandler(MsgSnapshot, HandleSnapshotMessage);
        }

        private void Update()
        {
            if (m_Manager == null || !m_Manager.IsListening || m_Manager.CustomMessagingManager == null)
            {
                return;
            }

            if (m_Manager.IsServer)
            {
                m_SnapshotTimer += Time.unscaledDeltaTime;
                if (m_SnapshotTimer >= SendInterval)
                {
                    m_SnapshotTimer = 0f;
                    TickHostSnapshot();
                }
            }
            else
            {
                m_StateTimer += Time.unscaledDeltaTime;
                if (m_StateTimer >= SendInterval)
                {
                    m_StateTimer = 0f;
                    SendClientState();
                }
            }
        }

        private void SendClientState()
        {
            if (LocalPositionProvider == null)
            {
                return;
            }

            Vector2 pos = LocalPositionProvider();
            using (FastBufferWriter writer = new FastBufferWriter(64, Allocator.Temp))
            {
                writer.WriteValueSafe(PlayerIdentity.LocalSteamId);
                writer.WriteValueSafe(pos.x);
                writer.WriteValueSafe(pos.y);
                m_Manager.CustomMessagingManager.SendNamedMessage(
                    MsgState, NetworkManager.ServerClientId, writer, NetworkDelivery.UnreliableSequenced);
            }
        }

        private void TickHostSnapshot()
        {
            Vector2 localPos = LocalPositionProvider != null ? LocalPositionProvider() : Vector2.zero;
            m_HostStates[PlayerIdentity.LocalSteamId] = new DemoPlayerSnapshot
            {
                SteamId = PlayerIdentity.LocalSteamId,
                Name = PlayerIdentity.PlayerName,
                Position = localPos
            };

            m_Snapshots.Clear();
            foreach (KeyValuePair<ulong, DemoPlayerSnapshot> kv in m_HostStates)
            {
                m_Snapshots.Add(kv.Value);
            }

            m_SendTargets.Clear();
            IReadOnlyList<ulong> ids = m_Manager.ConnectedClientsIds;
            for (int i = 0; i < ids.Count; i++)
            {
                if (ids[i] != m_Manager.LocalClientId)
                {
                    m_SendTargets.Add(ids[i]);
                }
            }
            if (m_SendTargets.Count == 0)
            {
                return;
            }

            using (FastBufferWriter writer = new FastBufferWriter(1024, Allocator.Temp, 4096))
            {
                writer.WriteValueSafe(m_Snapshots.Count);
                for (int i = 0; i < m_Snapshots.Count; i++)
                {
                    DemoPlayerSnapshot s = m_Snapshots[i];
                    writer.WriteValueSafe(s.SteamId);
                    writer.WriteValueSafe(s.Name ?? "Player");
                    writer.WriteValueSafe(s.Position.x);
                    writer.WriteValueSafe(s.Position.y);
                }
                m_Manager.CustomMessagingManager.SendNamedMessage(
                    MsgSnapshot, m_SendTargets, writer, NetworkDelivery.UnreliableSequenced);
            }
        }

        private void HandleClientConnected(ulong clientId)
        {
            if (m_Manager == null || m_Manager.IsServer)
            {
                return;
            }
            if (clientId != m_Manager.LocalClientId)
            {
                return;
            }

            using (FastBufferWriter writer = new FastBufferWriter(256, Allocator.Temp, 512))
            {
                writer.WriteValueSafe(PlayerIdentity.LocalSteamId);
                writer.WriteValueSafe(PlayerIdentity.PlayerName);
                m_Manager.CustomMessagingManager.SendNamedMessage(
                    MsgHello, NetworkManager.ServerClientId, writer, NetworkDelivery.ReliableSequenced);
            }
        }

        private void HandleClientDisconnected(ulong clientId)
        {
            if (m_Manager == null || !m_Manager.IsServer || clientId == m_Manager.LocalClientId)
            {
                return;
            }
            if (m_SteamIdByClientId.TryGetValue(clientId, out ulong steamId))
            {
                m_SteamIdByClientId.Remove(clientId);
                m_HostStates.Remove(steamId);
            }
        }

        private void HandleTransportFailure()
        {
            Debug.LogWarning("[Demo] 网络传输失败");
        }

        private void HandleHelloMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (m_Manager == null || !m_Manager.IsServer)
            {
                return;
            }

            reader.ReadValueSafe(out ulong steamId);
            reader.ReadValueSafe(out string name);

            if (steamId == 0 || steamId == PlayerIdentity.LocalSteamId)
            {
                return;
            }

            m_SteamIdByClientId[senderClientId] = steamId;
            if (!m_HostStates.ContainsKey(steamId))
            {
                m_HostStates[steamId] = new DemoPlayerSnapshot
                {
                    SteamId = steamId,
                    Name = string.IsNullOrEmpty(name) ? "Player" : name,
                    Position = new Vector2(0f, -1f)
                };
            }
        }

        private void HandleStateMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (m_Manager == null || !m_Manager.IsServer)
            {
                return;
            }

            reader.ReadValueSafe(out ulong steamId);
            reader.ReadValueSafe(out float x);
            reader.ReadValueSafe(out float y);

            if (!m_SteamIdByClientId.TryGetValue(senderClientId, out ulong allowed) || allowed != steamId)
            {
                return;
            }

            m_HostStates.TryGetValue(steamId, out DemoPlayerSnapshot snap);
            snap.SteamId = steamId;
            snap.Name = string.IsNullOrEmpty(snap.Name) ? "Player" : snap.Name;
            snap.Position = new Vector2(x, y);
            m_HostStates[steamId] = snap;
        }

        private void HandleSnapshotMessage(ulong senderClientId, FastBufferReader reader)
        {
            if (m_Manager == null || m_Manager.IsServer)
            {
                return;
            }

            reader.ReadValueSafe(out int count);
            if (count < 0 || count > 16)
            {
                return;
            }

            m_Snapshots.Clear();
            for (int i = 0; i < count; i++)
            {
                reader.ReadValueSafe(out ulong steamId);
                reader.ReadValueSafe(out string name);
                reader.ReadValueSafe(out float x);
                reader.ReadValueSafe(out float y);

                m_Snapshots.Add(new DemoPlayerSnapshot
                {
                    SteamId = steamId,
                    Name = string.IsNullOrEmpty(name) ? "Player" : name,
                    Position = new Vector2(x, y)
                });
            }
        }
    }
}
