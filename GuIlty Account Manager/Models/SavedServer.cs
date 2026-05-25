namespace GuIltyAccountManager.Models
{
    public class SavedServer
    {
        public string Name       { get; set; } = "";
        public long   PlaceId    { get; set; }
        public string JoinMode   { get; set; } = "Any";   // Any, Lowest, RandomLow, Private
        public string? AccessCode { get; set; }           // VIP / private server code
        public string? ServerId  { get; set; }            // specific job ID
    }
}
