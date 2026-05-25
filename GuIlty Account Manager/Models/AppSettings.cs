namespace GuIltyAccountManager.Models
{
    public class AppSettings
    {
        public string Theme { get; set; } = "Dark Purple";
        public bool ServerEnabled { get; set; } = false;
        public int ServerPort { get; set; } = 7963;
        public string ServerToken { get; set; } = "";
        public bool GetCookieEnabled { get; set; } = false;
        public bool GetAccountsEnabled { get; set; } = false;
        public int LaunchDelay { get; set; } = 5;
        public string DiscordInvite { get; set; } = "https://discord.gg/Z3vNjHKF3w";
        public string Website { get; set; } = "https://guiltyhub.lol";

        // Multi-instance
        public bool MultiInstanceEnabled { get; set; } = true;

        // Password lock
        public bool PasswordEnabled { get; set; } = false;
        public string PasswordSalt { get; set; } = "";
        public string PasswordVerifier { get; set; } = "";

        // Launch guards
        public bool CheckActiveBeforeLaunch { get; set; } = true;

        // Pro license key
        public string LicenseKey { get; set; } = "";

        // Auto-update
        public bool AutoUpdate { get; set; } = true;

        // Captcha solving (2captcha / NoCaptcha compatible)
        public string CaptchaApiKey      { get; set; } = "";
        public string CaptchaProvider    { get; set; } = "NoCaptcha AI";

        // Macro hotkeys (virtual-key codes)
        public int HotkeyRecord { get; set; } = 0x75; // F6
        public int HotkeyPlay { get; set; } = 0x76;   // F7
        public int HotkeyStop { get; set; } = 0x77;   // F8
    }
}
