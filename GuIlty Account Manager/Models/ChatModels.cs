using System;
using Newtonsoft.Json;

namespace GuIltyAccountManager.Models
{
    public class ChatRoom
    {
        [JsonProperty("id")]         public string Id          { get; set; } = "";
        [JsonProperty("name")]       public string Name        { get; set; } = "";
        [JsonProperty("code")]       public string Code        { get; set; } = "";
        [JsonProperty("created_by")] public string? CreatedBy  { get; set; }
        [JsonProperty("is_public")]  public bool   IsPublic    { get; set; }
        [JsonProperty("invite_only")]public bool   InviteOnly  { get; set; }
        [JsonProperty("created_at")] public DateTime CreatedAt { get; set; }

        [JsonIgnore] public bool IsOwner => CreatedBy == Services.SupabaseAuthService.UserId;
    }

    public class ChatMessage
    {
        [JsonProperty("id")]         public string Id         { get; set; } = "";
        [JsonProperty("room_id")]    public string RoomId     { get; set; } = "";
        [JsonProperty("user_id")]    public string? UserId    { get; set; }
        [JsonProperty("username")]   public string Username   { get; set; } = "";
        [JsonProperty("content")]    public string Content    { get; set; } = "";
        [JsonProperty("created_at")] public DateTime CreatedAt { get; set; }

        [JsonIgnore] public bool IsMe => UserId == Services.SupabaseAuthService.UserId;
    }

    public class ChatMember
    {
        [JsonProperty("user_id")]    public string UserId    { get; set; } = "";
        [JsonProperty("room_id")]    public string RoomId    { get; set; } = "";
        [JsonProperty("joined_at")]  public DateTime JoinedAt { get; set; }
    }
}
