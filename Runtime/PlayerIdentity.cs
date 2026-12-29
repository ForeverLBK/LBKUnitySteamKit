namespace UnitySteamKit
{
    /// <summary>
    /// 本地玩家身份的统一出口。
    /// 真实 Steam 身份与本地联调假身份都只写入这里；联机协议、UI、玩法逻辑只读这里，
    /// 不关心身份来源，也不依赖 SteamManager 的账号字段。
    /// </summary>
    public static class PlayerIdentity
    {
        public static ulong LocalSteamId { get; private set; }
        public static string PlayerName { get; private set; } = "Player";
        public static bool IsLocalDevIdentity { get; private set; }

        public static void SetSteamIdentity(ulong steamId, string playerName)
        {
            LocalSteamId = steamId;
            PlayerName = string.IsNullOrEmpty(playerName) ? "Player" : playerName;
            IsLocalDevIdentity = false;
        }

        public static void SetDevIdentity(ulong mockSteamId, string playerName)
        {
            LocalSteamId = mockSteamId;
            PlayerName = string.IsNullOrEmpty(playerName) ? "Dev" : playerName;
            IsLocalDevIdentity = true;
        }

        public static void Reset()
        {
            LocalSteamId = 0;
            PlayerName = "Player";
            IsLocalDevIdentity = false;
        }
    }
}
