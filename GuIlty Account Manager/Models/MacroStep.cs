namespace GuIltyAccountManager.Models
{
    public enum MacroStepKind
    {
        Click,
        RightClick,
        Key,
        Delay,
        TypeText
    }

    public class MacroStep
    {
        public MacroStepKind Kind { get; set; } = MacroStepKind.Click;
        /// <summary>0.0–1.0 relative to the game client area (works on any cascaded window size).</summary>
        public double RelX { get; set; }
        public double RelY { get; set; }
        public int KeyVk { get; set; }
        public int DelayMs { get; set; } = 300;
        public string? Label { get; set; }
        /// <summary>For TypeText, or template: {username} {note} {random}</summary>
        public string Text { get; set; } = "";
    }
}
