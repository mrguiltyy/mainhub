using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GuIltyAccountManager.Models;
using Newtonsoft.Json;

namespace GuIltyAccountManager.Services
{
    public static class MacroStorageService
    {
        private static readonly string MacrosFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "GuIltyAccountManager", "macros.json");

        public static MacroLibrary Load()
        {
            try
            {
                if (!File.Exists(MacrosFile))
                    return CreateDefaults();

                var lib = JsonConvert.DeserializeObject<MacroLibrary>(File.ReadAllText(MacrosFile));
                if (lib == null || lib.Macros.Count == 0)
                    return CreateDefaults();

                lib.Mailbox ??= new MailboxSettings();
                EnsureBuiltIns(lib);
                return lib;
            }
            catch
            {
                return CreateDefaults();
            }
        }

        public static void Save(MacroLibrary lib)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(MacrosFile)!);
            File.WriteAllText(MacrosFile, JsonConvert.SerializeObject(lib, Formatting.Indented));
        }

        public static GameMacro? Find(MacroLibrary lib, string id) =>
            lib.Macros.FirstOrDefault(m => m.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

        public static GameMacro GetOrCreateSession(MacroLibrary lib, string name)
        {
            string id = "session_" + name.ToLower().Replace(" ", "_");
            var existing = Find(lib, id);
            if (existing != null) return existing;

            var m = new GameMacro
            {
                Id = id,
                Name = name,
                Category = "Session",
                Calibrated = false
            };
            lib.Macros.Add(m);
            return m;
        }

        private static void EnsureBuiltIns(MacroLibrary lib)
        {
            foreach (var builtIn in CreateDefaults().Macros)
            {
                if (lib.Macros.Any(m => m.Id == builtIn.Id)) continue;
                lib.Macros.Add(builtIn);
            }
        }

        private static MacroLibrary CreateDefaults()
        {
            var lib = new MacroLibrary
            {
                GameName = "Pet Sim 99",
                Mailbox = new MailboxSettings()
            };

            lib.Macros.Add(Make("tp_spawn", "TP Spawn", "Teleport"));
            lib.Macros.Add(Make("mailbox_walk", "Walk to mailbox", "Mailbox"));
            lib.Macros.Add(Make("mailbox_ui", "Open mailbox", "Mailbox"));
            lib.Macros.Add(Make("mailbox_note", "Click note box", "Mailbox"));
            lib.Macros.Add(Make("mailbox_confirm", "Confirm send", "Mailbox"));

            foreach (var tier in new[] { "500k", "1m", "10m", "100m", "1b" })
                lib.Macros.Add(Make($"gem_{tier}", $"Gems {tier}", "GemTier"));

            lib.Macros.Add(Make("my_session", "My session", "Session"));

            Save(lib);
            return lib;
        }

        private static GameMacro Make(string id, string name, string cat) => new()
        {
            Id = id,
            Name = name,
            Category = cat,
            Calibrated = false,
            Steps = new List<MacroStep>()
        };
    }
}
