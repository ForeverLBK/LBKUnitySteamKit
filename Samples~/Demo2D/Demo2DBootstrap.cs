using System.Collections.Generic;
using Steamworks;
using UnitySteamKit;
using UnityEngine;

namespace LBKUnitySteamKit.Demo
{
    /// <summary>
    /// 2D 横板示例入口（挂在 Demo2D.unity 的 Demo2DBootstrap 上，其余对象全部运行时创建）：
    /// - 一个平台 + 一个本地 Rigidbody2D 玩家（A/D 左右移动）；
    /// - 顶部 IMGUI：搜索房间 / 创建房间 / 加入房间（Steam Lobby），以及本地双 Editor 联调按钮；
    /// - 其他玩家进入后自动创建彩色方块代理并同步位置。
    /// </summary>
    public class Demo2DBootstrap : MonoBehaviour
    {
        private static Sprite s_SquareSprite;

        [Header("网络同步（可在 Inspector 调整）")]
        [Tooltip("位置同步频率 Hz：越高越跟手、流量略增；本地联调推荐 30~50，真实联网常用 20~30")]
        [Range(5f, 60f)]
        public float syncRateHz = 50f;

        [Tooltip("远端玩家插值收敛速度：越小越平滑但延迟越大；越大越跟手但可能抖动，推荐 15~40")]
        [Range(5f, 60f)]
        public float remoteInterpSpeed = 30f;

        private SteamManager m_Steam;
        private LobbyManager m_Lobby;
        private Demo2DNetwork m_Network;

        private GameObject m_LocalPlayer;
        private bool m_SteamReady;
        private bool m_LocalModeEntered;
        private bool m_WasListening;
        private string m_Status = "Starting...";

        private readonly List<RoomInfo> m_Rooms = new List<RoomInfo>();
        private readonly Dictionary<ulong, GameObject> m_RemotePlayers = new Dictionary<ulong, GameObject>();
        private readonly Dictionary<ulong, Vector2> m_RemoteTargets = new Dictionary<ulong, Vector2>();
        private readonly List<ulong> m_SeenIds = new List<ulong>();
        private readonly List<ulong> m_RemoveBuffer = new List<ulong>();

        private void Awake()
        {
            SteamKitConfig.MaxLobbyPlayers = 4;
            SteamKitConfig.LocalDevPort = 7777;
            SteamKitConfig.LobbyGameValue = "LBKUnitySteamKitDemo2D";
            SteamKitConfig.LobbyVersionValue = "1";
            SteamKitConfig.RoomNameSuffix = "'s Room";
            SteamKitConfig.DefaultRoomName = "Demo2D Room";

            BuildWorld();

            // 兼容场景里未序列化的旧字段，回退到默认值
            if (syncRateHz < 5f || syncRateHz > 60f) syncRateHz = 50f;
            if (remoteInterpSpeed < 5f || remoteInterpSpeed > 60f) remoteInterpSpeed = 30f;

            m_Network = gameObject.AddComponent<Demo2DNetwork>();
            m_Network.syncRateHz = syncRateHz;
            m_Network.LocalPositionProvider = GetLocalPlayerPosition;

            m_Steam = gameObject.AddComponent<SteamManager>();
            m_Lobby = gameObject.AddComponent<LobbyManager>();
            m_Lobby.Initialize();

            m_Lobby.OnRoomListUpdated += HandleRoomListUpdated;
            m_Lobby.OnLobbyEntered += HandleLobbyEntered;
            m_Lobby.OnLobbyError += HandleLobbyError;

            m_SteamReady = m_Steam.InitSteam();
            if (m_SteamReady)
            {
                m_Status = "Steam OK. Search or create a room.";
                m_Lobby.RefreshRoomList();
            }
            else
            {
                m_Status = "Steam unavailable (start Steam client / steam_appid.txt). Local Dev buttons still work.";
            }
        }

        private void OnDestroy()
        {
            if (m_Lobby != null)
            {
                m_Lobby.OnRoomListUpdated -= HandleRoomListUpdated;
                m_Lobby.OnLobbyEntered -= HandleLobbyEntered;
                m_Lobby.OnLobbyError -= HandleLobbyError;
            }
            ClearRemotePlayers();
        }

        private Vector2 GetLocalPlayerPosition()
        {
            return m_LocalPlayer != null ? (Vector2)m_LocalPlayer.transform.position : Vector2.zero;
        }

        // ---------------------------------------------------------------------
        // 场景搭建
        // ---------------------------------------------------------------------

        private void BuildWorld()
        {
            if (Camera.main == null)
            {
                GameObject camGo = new GameObject("DemoCamera");
                camGo.tag = "MainCamera";
                Camera cam = camGo.AddComponent<Camera>();
                cam.orthographic = true;
                cam.orthographicSize = 5f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.08f, 0.1f, 0.15f, 1f);
                camGo.transform.position = new Vector3(0f, 0f, -10f);
                camGo.AddComponent<AudioListener>();
            }

            // 唯一平台
            GameObject platform = new GameObject("Platform");
            SpriteRenderer platformSr = platform.AddComponent<SpriteRenderer>();
            platformSr.sprite = GetSquareSprite();
            platformSr.color = new Color(0.25f, 0.32f, 0.42f, 1f);
            platform.transform.position = new Vector3(0f, -3f, 0f);
            platform.transform.localScale = new Vector3(12f, 0.5f, 1f);
            platform.AddComponent<BoxCollider2D>();

            // 本地玩家（Rigidbody2D + 方块碰撞）
            m_LocalPlayer = new GameObject("LocalPlayer");
            m_LocalPlayer.transform.position = new Vector3(-4f, -1.5f, 0f);
            m_LocalPlayer.transform.localScale = new Vector3(0.8f, 0.8f, 1f);

            SpriteRenderer playerSr = m_LocalPlayer.AddComponent<SpriteRenderer>();
            playerSr.sprite = GetSquareSprite();
            playerSr.color = new Color(1f, 0.65f, 0.2f, 1f);
            playerSr.sortingOrder = 1;

            Rigidbody2D rb = m_LocalPlayer.AddComponent<Rigidbody2D>();
            rb.gravityScale = 2.5f;
            rb.freezeRotation = true;
            rb.interpolation = RigidbodyInterpolation2D.Interpolate;

            m_LocalPlayer.AddComponent<BoxCollider2D>();

            Demo2DPlayer player = m_LocalPlayer.AddComponent<Demo2DPlayer>();
            player.isLocal = true;
            player.moveSpeed = 6f;
            player.minX = -5.3f;
            player.maxX = 5.3f;
        }

        private static Sprite GetSquareSprite()
        {
            if (s_SquareSprite != null)
            {
                return s_SquareSprite;
            }

            Texture2D tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            tex.SetPixel(0, 0, Color.white);
            tex.Apply();
            tex.hideFlags = HideFlags.HideAndDontSave;
            s_SquareSprite = Sprite.Create(tex, new Rect(0f, 0f, 1f, 1f), new Vector2(0.5f, 0.5f), 1f);
            return s_SquareSprite;
        }

        // ---------------------------------------------------------------------
        // 每帧同步远端玩家代理
        // ---------------------------------------------------------------------

        private void Update()
        {
            if (m_Network == null)
            {
                return;
            }

            bool listening = m_Network.IsListening;
            if (listening)
            {
                m_WasListening = true;
                UpdateRemotePlayers();
            }
            else if (m_WasListening)
            {
                m_WasListening = false;
                ClearRemotePlayers();
                m_Status = "Disconnected.";
                if (m_Lobby != null && m_Lobby.InLobby)
                {
                    m_Lobby.LeaveRoom();
                }
            }
        }

        private void UpdateRemotePlayers()
        {
            m_SeenIds.Clear();

            IReadOnlyList<DemoPlayerSnapshot> snapshots = m_Network.Snapshots;
            for (int i = 0; i < snapshots.Count; i++)
            {
                DemoPlayerSnapshot snap = snapshots[i];
                if (snap.SteamId == PlayerIdentity.LocalSteamId)
                {
                    continue;
                }

                m_SeenIds.Add(snap.SteamId);

                if (!m_RemotePlayers.TryGetValue(snap.SteamId, out GameObject proxy) || proxy == null)
                {
                    proxy = CreateRemotePlayer(snap.SteamId, snap.Name);
                    m_RemotePlayers[snap.SteamId] = proxy;
                }
                m_RemoteTargets[snap.SteamId] = snap.Position;
            }

            if (m_RemotePlayers.Count > 0)
            {
                m_RemoveBuffer.Clear();
                foreach (KeyValuePair<ulong, GameObject> kv in m_RemotePlayers)
                {
                    if (!m_SeenIds.Contains(kv.Key))
                    {
                        m_RemoveBuffer.Add(kv.Key);
                    }
                }
                for (int i = 0; i < m_RemoveBuffer.Count; i++)
                {
                    ulong id = m_RemoveBuffer[i];
                    if (m_RemotePlayers.TryGetValue(id, out GameObject go) && go != null)
                    {
                        Destroy(go);
                    }
                    m_RemotePlayers.Remove(id);
                    m_RemoteTargets.Remove(id);
                }
            }

            // 插值收敛系数由 Inspector 的 remoteInterpSpeed 决定（默认 30 对应约 33ms 时间常数）
            float t = 1f - Mathf.Exp(-Mathf.Clamp(remoteInterpSpeed, 5f, 60f) * Time.deltaTime);
            foreach (KeyValuePair<ulong, GameObject> kv in m_RemotePlayers)
            {
                if (kv.Value == null)
                {
                    continue;
                }
                if (m_RemoteTargets.TryGetValue(kv.Key, out Vector2 target))
                {
                    Vector3 current = kv.Value.transform.position;
                    kv.Value.transform.position = Vector3.Lerp(current, new Vector3(target.x, target.y, 0f), t);
                }
            }
        }

        private GameObject CreateRemotePlayer(ulong steamId, string playerName)
        {
            GameObject go = new GameObject("RemotePlayer_" + playerName + "_" + steamId);
            go.transform.localScale = new Vector3(0.8f, 0.8f, 1f);

            SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = GetSquareSprite();
            sr.color = ColorForId(steamId);
            sr.sortingOrder = 1;
            return go;
        }

        private static Color ColorForId(ulong steamId)
        {
            uint h = (uint)(steamId ^ (steamId >> 32));
            float hue = (h % 997u) / 997f;
            return Color.HSVToRGB(hue, 0.65f, 0.95f);
        }

        private void ClearRemotePlayers()
        {
            foreach (KeyValuePair<ulong, GameObject> kv in m_RemotePlayers)
            {
                if (kv.Value != null)
                {
                    Destroy(kv.Value);
                }
            }
            m_RemotePlayers.Clear();
            m_RemoteTargets.Clear();
        }

        // ---------------------------------------------------------------------
        // Steam Lobby / 本地联调
        // ---------------------------------------------------------------------

        private void HandleRoomListUpdated(List<RoomInfo> rooms)
        {
            m_Rooms.Clear();
            if (rooms != null)
            {
                m_Rooms.AddRange(rooms);
            }
            // 不覆盖当前状态文本，避免把“加入中/连接中”的提示冲掉；房间数量显示在面板标题里
        }

        private void HandleLobbyError(string message)
        {
            Debug.LogWarning("[Demo] Lobby 错误：" + message);
            m_Status = message;
        }

        private void HandleLobbyEntered(CSteamID lobbyId, bool isHost)
        {
            Debug.Log("[Demo] 进入 Lobby：" + lobbyId.m_SteamID + "，isHost=" + isHost);
            if (isHost)
            {
                bool ok = m_Network.StartSteamHost();
                m_Status = ok ? "Steam host started. Waiting for players..." : "Failed to start Steam host.";
                if (!ok)
                {
                    m_Lobby.LeaveRoom();
                }
                return;
            }

            ulong hostId = LobbyManager.GetHostSteamId(lobbyId);
            if (hostId == 0)
            {
                m_Status = "Invalid room host info.";
                m_Lobby.LeaveRoom();
                return;
            }

            bool started = m_Network.StartSteamClient(hostId);
            m_Status = started ? "Connecting to Steam host..." : "Failed to connect Steam host.";
            if (!started)
            {
                m_Lobby.LeaveRoom();
            }
        }

        private void JoinRoom(RoomInfo room)
        {
            if (room == null || !room.IsJoinable)
            {
                return;
            }
            Debug.Log("[Demo] 点击加入房间：" + room.Name + " lobby=" + room.LobbyId.m_SteamID);
            m_Status = "Joining room: " + room.Name + "...";
            m_Lobby.JoinRoom(room.LobbyId);
        }

        private void StartLocalHost()
        {
            m_LocalModeEntered = true;
            bool ok = m_Network.StartLocalHost(SteamKitConfig.LocalDevPort);
            m_Status = ok ? "Local host started on 127.0.0.1:" + SteamKitConfig.LocalDevPort : "Failed to start local host (port busy?).";
        }

        private void StartLocalClient()
        {
            m_LocalModeEntered = true;
            bool ok = m_Network.StartLocalClient(SteamKitConfig.LocalDevPort);
            m_Status = ok ? "Connecting to local host 127.0.0.1:" + SteamKitConfig.LocalDevPort + "..." : "Failed to start local client.";
        }

        private void LeaveSession()
        {
            if (m_Network != null)
            {
                m_Network.StopNetwork();
            }
            if (m_Lobby != null && m_Lobby.InLobby)
            {
                m_Lobby.LeaveRoom();
            }
            ClearRemotePlayers();
            m_Status = "Left session.";
        }

        // ---------------------------------------------------------------------
        // 简易 IMGUI 面板
        // ---------------------------------------------------------------------

        private void OnGUI()
        {
            float panelHeight = Mathf.Min(Screen.height - 24f, 560f);
            GUILayout.BeginArea(new Rect(12f, 12f, 460f, panelHeight), GUI.skin.box);

            GUILayout.Label("LBKUnitySteamKit - 2D Demo");
            GUILayout.Label("Player: " + PlayerIdentity.PlayerName + "  (SteamId: " + PlayerIdentity.LocalSteamId + ")");
            GUILayout.Label("Controls: A / D to move left / right");
            GUILayout.Space(6f);

            if (m_Network != null && m_Network.IsListening)
            {
                DrawConnectedPanel();
            }
            else
            {
                DrawLobbyPanel();
            }

            GUILayout.FlexibleSpace();
            GUIStyle wrap = new GUIStyle(GUI.skin.label) { wordWrap = true };
            GUILayout.Label("Status: " + m_Status, wrap);

            GUILayout.EndArea();
        }

        private void DrawConnectedPanel()
        {
            string mode = m_Network.UsingLocalDev ? "Local Dev (127.0.0.1)" : "Steam";
            string role = m_Network.IsHost ? "Host" : "Client";
            GUILayout.Label("Connected: " + role + " / " + mode);

            IReadOnlyList<DemoPlayerSnapshot> snapshots = m_Network.Snapshots;
            GUILayout.Label("Players in sync: " + snapshots.Count);
            for (int i = 0; i < snapshots.Count; i++)
            {
                DemoPlayerSnapshot s = snapshots[i];
                string tag = s.SteamId == PlayerIdentity.LocalSteamId ? " (you)" : "";
                GUILayout.Label("  - " + s.Name + tag + "  x=" + s.Position.x.ToString("F1"));
            }

            GUILayout.Space(8f);
            if (GUILayout.Button("Leave / Disconnect"))
            {
                LeaveSession();
            }
        }

        private void DrawLobbyPanel()
        {
            bool steamReady = m_SteamReady && !m_LocalModeEntered;

            GUILayout.Label("Steam Rooms (" + m_Rooms.Count + ")" + (steamReady ? "" : " (unavailable in this session)"));
            GUILayout.BeginHorizontal();
            GUI.enabled = steamReady;
            if (GUILayout.Button("Search Rooms"))
            {
                m_Status = "Searching rooms...";
                m_Lobby.RefreshRoomList();
            }
            if (GUILayout.Button("Create Room"))
            {
                m_Status = "Creating room...";
                m_Lobby.CreateRoom();
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            if (steamReady)
            {
                if (m_Rooms.Count == 0)
                {
                    GUILayout.Label("  No rooms yet.");
                }
                else
                {
                    for (int i = 0; i < m_Rooms.Count; i++)
                    {
                        RoomInfo room = m_Rooms[i];
                        GUILayout.BeginHorizontal();
                        GUILayout.Label(room.Name + " [" + room.Members + "/" + room.MaxMembers + "] " + room.State, GUILayout.ExpandWidth(true));
                        GUI.enabled = room.IsJoinable;
                        if (GUILayout.Button("Join", GUILayout.Width(64f)))
                        {
                            JoinRoom(room);
                        }
                        GUI.enabled = true;
                        GUILayout.EndHorizontal();
                    }
                }
            }

            GUILayout.Space(10f);
            GUILayout.Label("Local Dev (two editors on one machine, no second Steam account)");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Create Local Host"))
            {
                StartLocalHost();
            }
            if (GUILayout.Button("Join Local Client"))
            {
                StartLocalClient();
            }
            GUILayout.EndHorizontal();
        }
    }
}
