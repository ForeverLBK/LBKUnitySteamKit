namespace UnitySteamKit
{
    /// <summary>
    /// 通用包配置。项目可在启动前覆盖这些静态字段，也可直接沿用默认值。
    /// 开发期默认使用 Valve 公共测试 AppID 480；上线前改为自有 AppID，并移除 steam_appid.txt。
    /// </summary>
    public static class SteamKitConfig
    {
        public static uint AppId = 480;

        public static int MaxLobbyPlayers = 4;
        public static ushort LocalDevPort = 7777;
        public static string LocalDevNamePrefix = "Dev-";

        // Lobby 过滤条件：不同游戏/版本互不干扰
        public static string LobbyGameKey = "game";
        public static string LobbyGameValue = "game";
        public static string LobbyVersionKey = "version";
        public static string LobbyVersionValue = "1";

        // Lobby 元数据键
        public static string LobbyNameKey = "name";
        public static string LobbyHostSteamIdKey = "hostSteamId";
        public static string LobbyHostNameKey = "hostName";
        public static string LobbyStateKey = "state";

        // 房间状态值
        public static string LobbyStateWaiting = "waiting";
        public static string LobbyStatePlaying = "playing";

        // 房间名展示
        public static string RoomNameSuffix = "'s Room";
        public static string DefaultRoomName = "Room";
    }
}
