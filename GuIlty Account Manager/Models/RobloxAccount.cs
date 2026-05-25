using System.Collections.Generic;

namespace GuIltyAccountManager.Models
{
    public class RobloxAccount
    {
        // ── Identity ─────────────────────────────────────────────────────────
        public string Username       { get; set; } = "";
        public string DisplayName    { get; set; } = "";
        public string Alias          { get; set; } = "";
        public string Description    { get; set; } = "";
        public string Group          { get; set; } = "Default";
        public long   UserId         { get; set; }

        // ── Security ─────────────────────────────────────────────────────────
        public string EncryptedCookie { get; set; } = "";

        // ── Presence (runtime, not serialised) ───────────────────────────────
        [Newtonsoft.Json.JsonIgnore] public int  PresenceType  { get; set; } = 0; // 0=offline 1=online 2=ingame
        [Newtonsoft.Json.JsonIgnore] public string AvatarUrl   { get; set; } = "";
        [Newtonsoft.Json.JsonIgnore] public long  Robux        { get; set; } = -1;

        // ── Process tracking (runtime, not serialised) ────────────────────────
        /// <summary>
        /// Unique browser-tracker-id assigned on first launch. Stays the same
        /// across launches for this account so we can find and kill the old
        /// Roblox window before re-launching.
        /// </summary>
        [Newtonsoft.Json.JsonIgnore] public string BrowserTrackerId { get; set; } = "";

        // ── Launch preferences ────────────────────────────────────────────────
        public string? PreferredPlaceId  { get; set; }
        public string? PreferredServerId { get; set; }
        public string? VipCode           { get; set; }

        // ── Window position memory ────────────────────────────────────────────
        public int? WindowX      { get; set; }
        public int? WindowY      { get; set; }
        public int? WindowWidth  { get; set; }
        public int? WindowHeight { get; set; }

        // ── Custom fields ─────────────────────────────────────────────────────
        public Dictionary<string, string> CustomFields { get; set; } = new();

        // ── Helpers ───────────────────────────────────────────────────────────
        public string GetField(string key) =>
            CustomFields.TryGetValue(key, out var v) ? v : "";

        public void SetField(string key, string value) =>
            CustomFields[key] = value;

        /// <summary>Display label shown in the account list.</summary>
        public string DisplayLabel =>
            !string.IsNullOrWhiteSpace(Alias) ? $"{Alias} ({Username})" : Username;
    }
}
