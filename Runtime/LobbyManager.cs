using System;
using System.Collections.Generic;
using Steamworks;
using UnityEngine;

namespace UnitySteamKit
{
    public class RoomInfo
    {
        public CSteamID LobbyId;
        public string Name = "";
        public string HostName = "";
        public string State = SteamKitConfig.LobbyStateWaiting;
        public int Members;
        public int MaxMembers = SteamKitConfig.MaxLobbyPlayers;

        public bool IsJoinable =>
            State != SteamKitConfig.LobbyStatePlaying && Members < MaxMembers;
    }

    /// <summary>
    /// Steam Lobby 的列表、创建、加入、离开、邀请与房主状态标记。
    /// 只负责“房间/组队”层，不含任何玩法数据。
    /// </summary>
    public class LobbyManager : MonoBehaviour
    {
        public event Action<List<RoomInfo>> OnRoomListUpdated;
        public event Action<CSteamID, bool> OnLobbyEntered; // lobbyId, isHost
        public event Action OnLobbyLeft;
        public event Action<string> OnLobbyError;

        private CallResult<LobbyCreated_t> m_LobbyCreatedResult;
        private CallResult<LobbyEnter_t> m_LobbyEnterResult;
        private Callback<LobbyEnter_t> m_LobbyEnter;
        private CallResult<LobbyMatchList_t> m_LobbyMatchListResult;
        private Callback<LobbyDataUpdate_t> m_LobbyDataUpdate;
        private Callback<GameLobbyJoinRequested_t> m_GameLobbyJoinRequested;

        private bool m_CallbacksReady;
        private bool m_Creating;
        private bool m_PendingJoin;
        private ulong m_PendingJoinLobbyId;
        private bool m_RequestedPendingData;
        private ulong m_CurrentLobbyId;

        private readonly List<RoomInfo> m_Rooms = new List<RoomInfo>();

        public bool InLobby => m_CurrentLobbyId != 0;
        public CSteamID CurrentLobbyId => new CSteamID(m_CurrentLobbyId);

        public bool IsHost
        {
            get
            {
                if (!InLobby || SteamManager.Instance == null || !SteamManager.Instance.Initialized)
                {
                    return false;
                }
                return SteamMatchmaking.GetLobbyOwner(CurrentLobbyId) == SteamUser.GetSteamID();
            }
        }

        public string CurrentLobbyName
        {
            get
            {
                if (!InLobby)
                {
                    return "";
                }
                string name = SteamMatchmaking.GetLobbyData(CurrentLobbyId, SteamKitConfig.LobbyNameKey);
                return string.IsNullOrEmpty(name) ? SteamKitConfig.DefaultRoomName : name;
            }
        }

        public string CurrentLobbyState
        {
            get
            {
                if (!InLobby)
                {
                    return "";
                }
                return SteamMatchmaking.GetLobbyData(CurrentLobbyId, SteamKitConfig.LobbyStateKey);
            }
        }

        /// <summary>当前 Lobby 成员数（未进入房间返回 0）。</summary>
        public int MemberCount
        {
            get
            {
                if (!InLobby)
                {
                    return 0;
                }
                try
                {
                    return SteamMatchmaking.GetNumLobbyMembers(CurrentLobbyId);
                }
                catch (Exception)
                {
                    return 0;
                }
            }
        }

        /// <summary>
        /// 读取房主 SteamId：优先使用 Steam 实时房主（加入房间后立即可用），
        /// 读不到时回退到 Lobby 元数据；无效时返回 0。
        /// </summary>
        public static ulong GetHostSteamId(CSteamID lobby)
        {
            if (!lobby.IsValid())
            {
                return 0;
            }
            try
            {
                CSteamID owner = SteamMatchmaking.GetLobbyOwner(lobby);
                if (owner.IsValid() && owner.m_SteamID != 0)
                {
                    return owner.m_SteamID;
                }
            }
            catch (Exception)
            {
                // ignored
            }
            string hostSteamIdStr = SteamMatchmaking.GetLobbyData(lobby, SteamKitConfig.LobbyHostSteamIdKey);
            return ulong.TryParse(hostSteamIdStr, out ulong hostId) ? hostId : 0;
        }

        public void Initialize()
        {
            if (m_CallbacksReady)
            {
                return;
            }

            m_LobbyCreatedResult = CallResult<LobbyCreated_t>.Create(HandleLobbyCreated);
            m_LobbyEnterResult = CallResult<LobbyEnter_t>.Create(HandleLobbyEnterCallResult);
            m_LobbyEnter = Callback<LobbyEnter_t>.Create(HandleLobbyEnter);
            m_LobbyMatchListResult = CallResult<LobbyMatchList_t>.Create(HandleLobbyMatchList);
            m_LobbyDataUpdate = Callback<LobbyDataUpdate_t>.Create(HandleLobbyDataUpdate);
            m_GameLobbyJoinRequested = Callback<GameLobbyJoinRequested_t>.Create(HandleGameLobbyJoinRequested);
            m_CallbacksReady = true;
        }

        public bool RefreshRoomList()
        {
            if (SteamManager.Instance == null || !SteamManager.Instance.Initialized)
            {
                OnLobbyError?.Invoke("Steam 尚未初始化");
                return false;
            }

            try
            {
                SteamMatchmaking.AddRequestLobbyListStringFilter(
                    SteamKitConfig.LobbyGameKey, SteamKitConfig.LobbyGameValue, ELobbyComparison.k_ELobbyComparisonEqual);
                SteamMatchmaking.AddRequestLobbyListStringFilter(
                    SteamKitConfig.LobbyVersionKey, SteamKitConfig.LobbyVersionValue, ELobbyComparison.k_ELobbyComparisonEqual);
                SteamMatchmaking.AddRequestLobbyListFilterSlotsAvailable(1);
                SteamMatchmaking.AddRequestLobbyListDistanceFilter(ELobbyDistanceFilter.k_ELobbyDistanceFilterWorldwide);
                SteamMatchmaking.AddRequestLobbyListResultCountFilter(8);
                SteamAPICall_t call = SteamMatchmaking.RequestLobbyList();
                m_LobbyMatchListResult.Set(call);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError("[Lobby] 刷新房间列表异常：" + e);
                OnLobbyError?.Invoke("刷新房间列表失败");
                return false;
            }
        }

        public void CreateRoom()
        {
            if (SteamManager.Instance == null || !SteamManager.Instance.Initialized)
            {
                OnLobbyError?.Invoke("Steam 尚未初始化");
                return;
            }
            if (InLobby || m_Creating || m_PendingJoin)
            {
                return;
            }

            m_Creating = true;
            try
            {
                SteamAPICall_t call = SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypePublic, SteamKitConfig.MaxLobbyPlayers);
                m_LobbyCreatedResult.Set(call);
            }
            catch (Exception e)
            {
                m_Creating = false;
                Debug.LogError("[Lobby] 创建房间异常：" + e);
                OnLobbyError?.Invoke("创建房间失败");
            }
        }

        public void JoinRoom(CSteamID lobbyId)
        {
            if (SteamManager.Instance == null || !SteamManager.Instance.Initialized)
            {
                OnLobbyError?.Invoke("Steam 尚未初始化");
                return;
            }
            if (InLobby || m_Creating || m_PendingJoin)
            {
                return;
            }
            if (!lobbyId.IsValid())
            {
                OnLobbyError?.Invoke("无效的房间");
                return;
            }

            m_PendingJoin = true;
            m_PendingJoinLobbyId = lobbyId.m_SteamID;
            m_RequestedPendingData = false;
            try
            {
                SteamAPICall_t call = SteamMatchmaking.JoinLobby(lobbyId);
                m_LobbyEnterResult.Set(call);
            }
            catch (Exception e)
            {
                m_PendingJoin = false;
                m_PendingJoinLobbyId = 0;
                Debug.LogError("[Lobby] 加入房间异常：" + e);
                OnLobbyError?.Invoke("加入房间失败");
            }
        }

        public void LeaveRoom()
        {
            bool wasInLobby = InLobby;
            ulong lobbyId = m_CurrentLobbyId;

            m_CurrentLobbyId = 0;
            m_Creating = false;
            m_PendingJoin = false;
            m_PendingJoinLobbyId = 0;
            m_RequestedPendingData = false;

            if (wasInLobby)
            {
                try
                {
                    SteamMatchmaking.LeaveLobby(new CSteamID(lobbyId));
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[Lobby] 离开房间异常：" + e.Message);
                }
                OnLobbyLeft?.Invoke();
            }
        }

        public bool SetLobbyState(string state)
        {
            if (!InLobby || !IsHost)
            {
                return false;
            }

            bool ok = SteamMatchmaking.SetLobbyData(CurrentLobbyId, SteamKitConfig.LobbyStateKey, state);
            // playing 时不可加入；切回 waiting 时必须恢复可加入，否则打完一局回大厅后好友仍进不来
            SteamMatchmaking.SetLobbyJoinable(CurrentLobbyId, state != SteamKitConfig.LobbyStatePlaying);
            return ok;
        }

        public void OpenInviteDialog()
        {
            if (!InLobby)
            {
                return;
            }
            try
            {
                SteamFriends.ActivateGameOverlayInviteDialog(CurrentLobbyId);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Lobby] 打开邀请面板异常：" + e.Message);
            }
        }

        public void ClearCurrentLobbyLocal()
        {
            m_CurrentLobbyId = 0;
            m_Creating = false;
            m_PendingJoin = false;
            m_PendingJoinLobbyId = 0;
            m_RequestedPendingData = false;
        }

        private void HandleLobbyCreated(LobbyCreated_t param, bool ioFailure)
        {
            m_Creating = false;
            if (ioFailure || param.m_eResult != EResult.k_EResultOK)
            {
                Debug.LogWarning("[Lobby] 创建房间失败：" + param.m_eResult + "，ioFailure=" + ioFailure);
                OnLobbyError?.Invoke("创建房间失败：" + param.m_eResult);
                return;
            }

            ulong lobbyId = param.m_ulSteamIDLobby;
            CSteamID lobby = new CSteamID(lobbyId);
            string persona = PlayerIdentity.PlayerName;
            string steamId = PlayerIdentity.LocalSteamId.ToString();

            SteamMatchmaking.SetLobbyData(lobby, SteamKitConfig.LobbyGameKey, SteamKitConfig.LobbyGameValue);
            SteamMatchmaking.SetLobbyData(lobby, SteamKitConfig.LobbyVersionKey, SteamKitConfig.LobbyVersionValue);
            SteamMatchmaking.SetLobbyData(lobby, SteamKitConfig.LobbyNameKey, persona + SteamKitConfig.RoomNameSuffix);
            SteamMatchmaking.SetLobbyData(lobby, SteamKitConfig.LobbyHostSteamIdKey, steamId);
            SteamMatchmaking.SetLobbyData(lobby, SteamKitConfig.LobbyHostNameKey, persona);
            SteamMatchmaking.SetLobbyData(lobby, SteamKitConfig.LobbyStateKey, SteamKitConfig.LobbyStateWaiting);
            SteamMatchmaking.SetLobbyJoinable(lobby, true);

            FinalizeEnter(lobby, true);
        }

        private void HandleLobbyEnterCallResult(LobbyEnter_t param, bool ioFailure)
        {
            if (ioFailure)
            {
                m_PendingJoin = false;
                m_PendingJoinLobbyId = 0;
                m_RequestedPendingData = false;
                OnLobbyError?.Invoke("加入房间失败：网络超时或请求失败");
                return;
            }
            HandleLobbyEnter(param);
        }

        private void HandleLobbyEnter(LobbyEnter_t param)
        {
            if (param.m_EChatRoomEnterResponse != (uint)EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
            {
                m_PendingJoin = false;
                m_PendingJoinLobbyId = 0;
                m_RequestedPendingData = false;
                Debug.LogWarning("[Lobby] 加入房间失败，响应码：" + param.m_EChatRoomEnterResponse);
                OnLobbyError?.Invoke("加入房间失败：房间可能已满、已开始或已关闭");
                return;
            }

            ulong lobbyId = param.m_ulSteamIDLobby;
            CSteamID lobby = new CSteamID(lobbyId);

            if (lobbyId == m_CurrentLobbyId)
            {
                return;
            }

            CSteamID owner = SteamMatchmaking.GetLobbyOwner(lobby);
            if (owner == SteamUser.GetSteamID())
            {
                // 房主自己进入会收到 LobbyEnter，但元数据要等 LobbyCreated 里写完后再最终确认
                if (m_Creating || (m_CurrentLobbyId == 0 && m_PendingJoin))
                {
                    return;
                }
                FinalizeEnter(lobby, true);
                return;
            }

            // 加入别人的 Lobby：GetLobbyOwner 在进入成功后即可用，不必等待元数据同步
            if (owner.IsValid() && owner.m_SteamID != 0)
            {
                string state = SteamMatchmaking.GetLobbyData(lobby, SteamKitConfig.LobbyStateKey);
                if (state == SteamKitConfig.LobbyStatePlaying)
                {
                    m_PendingJoin = false;
                    m_PendingJoinLobbyId = 0;
                    m_RequestedPendingData = false;
                    SteamMatchmaking.LeaveLobby(lobby);
                    OnLobbyError?.Invoke("该房间已经开始对局，无法加入");
                    return;
                }

                m_PendingJoin = false;
                m_PendingJoinLobbyId = 0;
                m_RequestedPendingData = false;
                FinalizeEnter(lobby, false);
                return;
            }

            // 房主信息暂时不可用时，回退到元数据同步流程
            m_PendingJoin = true;
            m_PendingJoinLobbyId = lobbyId;
            m_RequestedPendingData = false;
            TryFinalizePendingJoin();
        }

        private void TryFinalizePendingJoin()
        {
            if (!m_PendingJoin || m_PendingJoinLobbyId == 0)
            {
                return;
            }

            CSteamID lobby = new CSteamID(m_PendingJoinLobbyId);
            string hostSteamIdStr = SteamMatchmaking.GetLobbyData(lobby, SteamKitConfig.LobbyHostSteamIdKey);
            if (string.IsNullOrEmpty(hostSteamIdStr))
            {
                if (!m_RequestedPendingData)
                {
                    m_RequestedPendingData = true;
                    SteamMatchmaking.RequestLobbyData(lobby);
                }
                return;
            }

            string state = SteamMatchmaking.GetLobbyData(lobby, SteamKitConfig.LobbyStateKey);
            if (state == SteamKitConfig.LobbyStatePlaying)
            {
                m_PendingJoin = false;
                m_PendingJoinLobbyId = 0;
                m_RequestedPendingData = false;
                SteamMatchmaking.LeaveLobby(lobby);
                OnLobbyError?.Invoke("该房间已经开始对局，无法加入");
                return;
            }

            if (!ulong.TryParse(hostSteamIdStr, out ulong hostId) || hostId == 0)
            {
                m_PendingJoin = false;
                m_PendingJoinLobbyId = 0;
                m_RequestedPendingData = false;
                SteamMatchmaking.LeaveLobby(lobby);
                OnLobbyError?.Invoke("房间信息无效，无法加入");
                return;
            }

            m_PendingJoin = false;
            m_PendingJoinLobbyId = 0;
            m_RequestedPendingData = false;
            FinalizeEnter(lobby, false);
        }

        private void FinalizeEnter(CSteamID lobby, bool isHost)
        {
            if (m_CurrentLobbyId == lobby.m_SteamID)
            {
                return;
            }
            m_CurrentLobbyId = lobby.m_SteamID;
            m_Creating = false;
            m_PendingJoin = false;
            m_PendingJoinLobbyId = 0;
            m_RequestedPendingData = false;
            Debug.Log($"[Lobby] 进入房间 {lobby.m_SteamID}，isHost={isHost}");
            OnLobbyEntered?.Invoke(lobby, isHost);
        }

        private void HandleLobbyMatchList(LobbyMatchList_t param, bool ioFailure)
        {
            m_Rooms.Clear();
            int count = ioFailure ? 0 : (int)param.m_nLobbiesMatching;
            for (int i = 0; i < count; i++)
            {
                CSteamID lobby = SteamMatchmaking.GetLobbyByIndex(i);
                if (!lobby.IsValid())
                {
                    continue;
                }

                RoomInfo room = new RoomInfo { LobbyId = lobby };
                PopulateRoom(room, lobby);
                m_Rooms.Add(room);

                if (string.IsNullOrEmpty(SteamMatchmaking.GetLobbyData(lobby, SteamKitConfig.LobbyNameKey)))
                {
                    SteamMatchmaking.RequestLobbyData(lobby);
                }
            }

            OnRoomListUpdated?.Invoke(new List<RoomInfo>(m_Rooms));
        }

        private void HandleLobbyDataUpdate(LobbyDataUpdate_t param)
        {
            if (m_PendingJoin && param.m_ulSteamIDLobby == m_PendingJoinLobbyId && param.m_bSuccess != 0)
            {
                TryFinalizePendingJoin();
                return;
            }

            if (param.m_bSuccess == 0)
            {
                return;
            }

            RoomInfo room = m_Rooms.Find(r => r.LobbyId.m_SteamID == param.m_ulSteamIDLobby);
            if (room != null)
            {
                PopulateRoom(room, new CSteamID(param.m_ulSteamIDLobby));
                OnRoomListUpdated?.Invoke(new List<RoomInfo>(m_Rooms));
            }
        }

        private static void PopulateRoom(RoomInfo room, CSteamID lobby)
        {
            room.Members = SteamMatchmaking.GetNumLobbyMembers(lobby);
            int limit = SteamMatchmaking.GetLobbyMemberLimit(lobby);
            room.MaxMembers = limit > 0 ? limit : SteamKitConfig.MaxLobbyPlayers;

            string name = SteamMatchmaking.GetLobbyData(lobby, SteamKitConfig.LobbyNameKey);
            room.Name = string.IsNullOrEmpty(name) ? "（获取房间信息中…）" : name;

            string hostName = SteamMatchmaking.GetLobbyData(lobby, SteamKitConfig.LobbyHostNameKey);
            room.HostName = string.IsNullOrEmpty(hostName) ? "?" : hostName;

            string state = SteamMatchmaking.GetLobbyData(lobby, SteamKitConfig.LobbyStateKey);
            room.State = string.IsNullOrEmpty(state) ? SteamKitConfig.LobbyStateWaiting : state;
        }

        private void HandleGameLobbyJoinRequested(GameLobbyJoinRequested_t param)
        {
            // 通过 Steam 好友列表/Overlay“加入游戏”入口
            if (!InLobby && !m_PendingJoin && !m_Creating)
            {
                JoinRoom(param.m_steamIDLobby);
            }
        }

        private void OnDestroy()
        {
            m_LobbyCreatedResult?.Dispose();
            m_LobbyEnterResult?.Dispose();
            m_LobbyEnter?.Dispose();
            m_LobbyMatchListResult?.Dispose();
            m_LobbyDataUpdate?.Dispose();
            m_GameLobbyJoinRequested?.Dispose();
            m_CallbacksReady = false;
        }
    }
}
