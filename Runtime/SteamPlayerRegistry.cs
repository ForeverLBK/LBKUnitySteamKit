using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace UnitySteamKit
{
    /// <summary>联机会话中的玩家身份：NGO ClientId 与 SteamId / 昵称的对应关系。</summary>
    public sealed class SteamPlayerInfo
    {
        public ulong ClientId { get; }
        public ulong SteamId { get; }
        public string Name { get; }

        public SteamPlayerInfo(ulong clientId, ulong steamId, string name)
        {
            ClientId = clientId;
            SteamId = steamId;
            Name = string.IsNullOrEmpty(name) ? "Player" : name;
        }
    }

    /// <summary>
    /// 基于 NGO 命名消息的远端玩家身份登记表（通用基础设施，不含玩法）：
    /// - 客户端连上后与 Host 交换 SteamId / 昵称（取自 PlayerIdentity，本地联调假身份同样适用）；
    /// - Host 维护 ClientId → 身份映射，并向其它客户端广播玩家加入/离开；
    /// - 新客户端连入时会收到已存在玩家的身份，支持 2 人以上房间。
    /// 使用方式：StartHost / StartClient 成功后调用 Attach(networkManager)，会话结束时调用 Detach()。
    /// </summary>
    public sealed class SteamPlayerRegistry
    {
        public static SteamPlayerRegistry Instance { get; } = new SteamPlayerRegistry();

        /// <summary>玩家身份登记完成（客户端接入 / Host 收到新客户端身份 / 客户端得知其他玩家）。</summary>
        public event Action<SteamPlayerInfo> OnPlayerJoined;

        /// <summary>客户端断开连接（仅 Host 端与其它客户端会触发）。</summary>
        public event Action<SteamPlayerInfo> OnPlayerLeft;

        private const string MsgHello = "uskit_player_hello";
        private const string MsgJoined = "uskit_player_joined";
        private const string MsgLeft = "uskit_player_left";
        private const int PayloadCapacity = 512;

        private readonly Dictionary<ulong, SteamPlayerInfo> m_Players = new Dictionary<ulong, SteamPlayerInfo>();
        private readonly List<ulong> m_TargetBuffer = new List<ulong>();

        private NetworkManager m_Manager;
        private bool m_ListeningEvents;
        private bool m_HandlersRegistered;

        public NetworkManager Manager
        {
            get { return m_Manager; }
        }

        public int PlayerCount
        {
            get { return m_Players.Count; }
        }

        public SteamPlayerInfo LocalPlayer
        {
            get
            {
                if (m_Manager == null)
                {
                    return null;
                }
                return GetPlayer(m_Manager.LocalClientId);
            }
        }

        public SteamPlayerInfo HostPlayer
        {
            get { return GetPlayer(NetworkManager.ServerClientId); }
        }

        public IReadOnlyCollection<SteamPlayerInfo> AllPlayers
        {
            get { return m_Players.Values; }
        }

        public SteamPlayerInfo GetPlayer(ulong clientId)
        {
            if (m_Players.TryGetValue(clientId, out SteamPlayerInfo info))
            {
                return info;
            }
            return null;
        }

        /// <summary>绑定 NetworkManager 并注册身份握手处理器（幂等）。应在 StartHost / StartClient 成功后调用。</summary>
        public void Attach(NetworkManager networkManager)
        {
            if (networkManager == null)
            {
                return;
            }
            if (ReferenceEquals(m_Manager, networkManager) && m_ListeningEvents)
            {
                return;
            }

            Detach();

            m_Manager = networkManager;
            RegisterHandlers();

            m_Manager.OnClientConnectedCallback += HandleClientConnected;
            m_Manager.OnClientDisconnectCallback += HandleClientDisconnected;
            m_ListeningEvents = true;

            if (m_Manager.IsServer)
            {
                RegisterLocalIdentity();
            }
            else if (m_Manager.IsConnectedClient)
            {
                RegisterLocalIdentity();
                SendHelloToServer();
            }
        }

        /// <summary>解绑并清空玩家表（会话结束时调用）。</summary>
        public void Detach()
        {
            if (m_Manager != null)
            {
                if (m_ListeningEvents)
                {
                    m_Manager.OnClientConnectedCallback -= HandleClientConnected;
                    m_Manager.OnClientDisconnectCallback -= HandleClientDisconnected;
                }
                UnregisterHandlers();
            }

            m_Manager = null;
            m_ListeningEvents = false;
            m_Players.Clear();
            m_TargetBuffer.Clear();
        }

        private void RegisterLocalIdentity()
        {
            if (m_Manager == null)
            {
                return;
            }
            ulong localId = m_Manager.LocalClientId;
            m_Players[localId] = new SteamPlayerInfo(localId, PlayerIdentity.LocalSteamId, PlayerIdentity.PlayerName);
        }

        private void HandleClientConnected(ulong clientId)
        {
            if (m_Manager == null || m_Manager.IsServer)
            {
                return;
            }

            // 客户端连上：登记本地身份并向 Host 发送 hello（注意回调参数可能为 0，用 LocalClientId 作为键）
            RegisterLocalIdentity();
            SendHelloToServer();
        }

        private void HandleClientDisconnected(ulong clientId)
        {
            if (m_Manager == null)
            {
                return;
            }

            if (m_Manager.IsServer)
            {
                if (clientId == m_Manager.LocalClientId)
                {
                    return;
                }
                if (m_Players.TryGetValue(clientId, out SteamPlayerInfo info))
                {
                    m_Players.Remove(clientId);
                    BroadcastLeft(clientId);
                    OnPlayerLeft?.Invoke(info);
                }
                return;
            }

            if (clientId == m_Manager.LocalClientId)
            {
                // 本机与服务器断开，表由 Detach / 下次 Attach 清理
                m_Players.Clear();
            }
        }

        private void HandleHello(ulong senderClientId, FastBufferReader reader)
        {
            if (m_Manager == null)
            {
                return;
            }

            reader.ReadValueSafe(out ulong steamId);
            reader.ReadValueSafe(out string name);
            SteamPlayerInfo info = new SteamPlayerInfo(senderClientId, steamId, name);

            if (m_Manager.IsServer)
            {
                if (senderClientId == m_Manager.LocalClientId)
                {
                    return;
                }

                bool isNew = !m_Players.ContainsKey(senderClientId);
                m_Players[senderClientId] = info;

                // 回发 Host 身份，并把已存在的其它玩家身份发给新客户端
                SendHelloTo(senderClientId);
                SendExistingPlayersTo(senderClientId);

                if (isNew)
                {
                    BroadcastJoined(info, senderClientId);
                    OnPlayerJoined?.Invoke(info);
                }
                return;
            }

            if (senderClientId == NetworkManager.ServerClientId)
            {
                bool isNew = !m_Players.ContainsKey(senderClientId);
                m_Players[senderClientId] = info;
                if (isNew)
                {
                    OnPlayerJoined?.Invoke(info);
                }
            }
        }

        private void HandleJoined(ulong senderClientId, FastBufferReader reader)
        {
            if (m_Manager == null || m_Manager.IsServer)
            {
                return;
            }

            reader.ReadValueSafe(out ulong clientId);
            reader.ReadValueSafe(out ulong steamId);
            reader.ReadValueSafe(out string name);

            if (clientId == m_Manager.LocalClientId)
            {
                return;
            }

            bool isNew = !m_Players.ContainsKey(clientId);
            SteamPlayerInfo info = new SteamPlayerInfo(clientId, steamId, name);
            m_Players[clientId] = info;
            if (isNew)
            {
                OnPlayerJoined?.Invoke(info);
            }
        }

        private void HandleLeft(ulong senderClientId, FastBufferReader reader)
        {
            if (m_Manager == null || m_Manager.IsServer)
            {
                return;
            }

            reader.ReadValueSafe(out ulong clientId);
            if (m_Players.TryGetValue(clientId, out SteamPlayerInfo info))
            {
                m_Players.Remove(clientId);
                OnPlayerLeft?.Invoke(info);
            }
        }

        private void SendHelloToServer()
        {
            SendHelloTo(NetworkManager.ServerClientId);
        }

        private void SendHelloTo(ulong clientId)
        {
            if (!CanSend())
            {
                return;
            }

            using (FastBufferWriter writer = new FastBufferWriter(PayloadCapacity, Allocator.Temp))
            {
                writer.WriteValueSafe(PlayerIdentity.LocalSteamId);
                writer.WriteValueSafe(PlayerIdentity.PlayerName ?? string.Empty);
                m_Manager.CustomMessagingManager.SendNamedMessage(MsgHello, clientId, writer, NetworkDelivery.ReliableSequenced);
            }
        }

        private void SendExistingPlayersTo(ulong newClientId)
        {
            foreach (KeyValuePair<ulong, SteamPlayerInfo> kv in m_Players)
            {
                if (kv.Key == newClientId || kv.Key == NetworkManager.ServerClientId)
                {
                    continue;
                }
                SendJoinedTo(newClientId, kv.Value.ClientId, kv.Value.SteamId, kv.Value.Name);
            }
        }

        private void BroadcastJoined(SteamPlayerInfo info, ulong exceptClientId)
        {
            if (!CanSend() || !m_Manager.IsServer)
            {
                return;
            }

            m_TargetBuffer.Clear();
            IReadOnlyList<ulong> ids = m_Manager.ConnectedClientsIds;
            for (int i = 0; i < ids.Count; i++)
            {
                ulong id = ids[i];
                if (id == m_Manager.LocalClientId || id == exceptClientId)
                {
                    continue;
                }
                m_TargetBuffer.Add(id);
            }
            for (int i = 0; i < m_TargetBuffer.Count; i++)
            {
                SendJoinedTo(m_TargetBuffer[i], info.ClientId, info.SteamId, info.Name);
            }
        }

        private void SendJoinedTo(ulong targetClientId, ulong clientId, ulong steamId, string name)
        {
            if (!CanSend())
            {
                return;
            }

            using (FastBufferWriter writer = new FastBufferWriter(PayloadCapacity, Allocator.Temp))
            {
                writer.WriteValueSafe(clientId);
                writer.WriteValueSafe(steamId);
                writer.WriteValueSafe(name ?? string.Empty);
                m_Manager.CustomMessagingManager.SendNamedMessage(MsgJoined, targetClientId, writer, NetworkDelivery.ReliableSequenced);
            }
        }

        private void BroadcastLeft(ulong leftClientId)
        {
            if (!CanSend() || !m_Manager.IsServer)
            {
                return;
            }

            m_TargetBuffer.Clear();
            IReadOnlyList<ulong> ids = m_Manager.ConnectedClientsIds;
            for (int i = 0; i < ids.Count; i++)
            {
                ulong id = ids[i];
                if (id == m_Manager.LocalClientId || id == leftClientId)
                {
                    continue;
                }
                m_TargetBuffer.Add(id);
            }

            for (int i = 0; i < m_TargetBuffer.Count; i++)
            {
                using (FastBufferWriter writer = new FastBufferWriter(PayloadCapacity, Allocator.Temp))
                {
                    writer.WriteValueSafe(leftClientId);
                    m_Manager.CustomMessagingManager.SendNamedMessage(MsgLeft, m_TargetBuffer[i], writer, NetworkDelivery.ReliableSequenced);
                }
            }
        }

        private bool CanSend()
        {
            return m_Manager != null && m_Manager.IsListening && m_Manager.CustomMessagingManager != null;
        }

        private void RegisterHandlers()
        {
            if (m_Manager == null || m_Manager.CustomMessagingManager == null)
            {
                Debug.LogWarning("[SteamKit] CustomMessagingManager 不可用，玩家身份握手未注册");
                return;
            }

            m_Manager.CustomMessagingManager.RegisterNamedMessageHandler(MsgHello, HandleHello);
            m_Manager.CustomMessagingManager.RegisterNamedMessageHandler(MsgJoined, HandleJoined);
            m_Manager.CustomMessagingManager.RegisterNamedMessageHandler(MsgLeft, HandleLeft);
            m_HandlersRegistered = true;
        }

        private void UnregisterHandlers()
        {
            if (!m_HandlersRegistered)
            {
                return;
            }

            CustomMessagingManager cmm = m_Manager != null ? m_Manager.CustomMessagingManager : null;
            if (cmm != null)
            {
                cmm.UnregisterNamedMessageHandler(MsgHello);
                cmm.UnregisterNamedMessageHandler(MsgJoined);
                cmm.UnregisterNamedMessageHandler(MsgLeft);
            }
            m_HandlersRegistered = false;
        }
    }
}
