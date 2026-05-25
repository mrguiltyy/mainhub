namespace GuIltyAccountManager.Models
{
    public enum LoginStatus
    {
        Success,
        TwoFactorRequired,
        CaptchaRequired,
        InvalidCredentials,
        Error
    }

    public class LoginResult
    {
        public LoginStatus Status        { get; set; }
        public string?     Cookie        { get; set; }
        public string?     TwoFactorTicket     { get; set; }
        public string?     TwoFactorMediaType  { get; set; }
        public long?       UserId        { get; set; }
        public string?     Username      { get; set; }
        public string?     ErrorMessage  { get; set; }
    }
}
