using System.Collections.Generic;

namespace GuIltyAccountManager.Models
{
    public class GameMacro
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Category { get; set; } = "Session"; // Session, Teleport, GemTier, Mailbox
        public List<MacroStep> Steps { get; set; } = new();
        public bool Calibrated { get; set; }
        public int StepDelayMs { get; set; } = 400;
        public double SpeedMultiplier { get; set; } = 1.0;
        public int LoopCount { get; set; } = 1;
    }

    public class MacroLibrary
    {
        public string GameName { get; set; } = "Pet Sim 99";
        public List<GameMacro> Macros { get; set; } = new();
        public MailboxSettings Mailbox { get; set; } = new();
    }

    public class MailboxSettings
    {
        public string SpawnMacroId { get; set; } = "tp_spawn";
        public string WalkMacroId { get; set; } = "mailbox_walk";
        public string UiMacroId { get; set; } = "mailbox_ui";
        public string DefaultGemTierId { get; set; } = "gem_1m";
    }
}
