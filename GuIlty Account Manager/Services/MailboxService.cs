using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GuIltyAccountManager.Models;

namespace GuIltyAccountManager.Services
{
    public static class MailboxService
    {
        public static async Task<(int accounts, string error)> SendGemsFromAllAsync(
            MacroLibrary lib,
            string recipientUsername,
            string gemTierMacroId,
            IProgress<string>? progress = null,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(recipientUsername))
                return (0, "Enter a Roblox username to send to.");

            var gemMacro = MacroStorageService.Find(lib, gemTierMacroId);
            if (gemMacro == null || gemMacro.Steps.Count == 0)
                return (0, "Record the gem amount button first (Gem Tier macros).");

            var spawn = MacroStorageService.Find(lib, lib.Mailbox.SpawnMacroId);
            var walk  = MacroStorageService.Find(lib, lib.Mailbox.WalkMacroId);
            var open    = MacroStorageService.Find(lib, lib.Mailbox.UiMacroId);
            var confirm = MacroStorageService.Find(lib, "mailbox_confirm");
            var noteTap = MacroStorageService.Find(lib, "mailbox_note");

            if (spawn == null || spawn.Steps.Count == 0)
                return (0, "Record tp_spawn (teleport to spawn) first.");
            if (walk == null || walk.Steps.Count == 0)
                return (0, "Record mailbox_walk (walk to mailbox).");
            if (open == null || open.Steps.Count == 0)
                return (0, "Record mailbox_ui (open mailbox + click username box).");
            if (noteTap == null || noteTap.Steps.Count == 0)
                return (0, "Record mailbox_note (click the note/gift message box).");
            if (confirm == null || confirm.Steps.Count == 0)
                return (0, "Record mailbox_confirm (send button).");

            var layouts = WindowLayoutService.ScanLayouts();
            if (layouts.Count == 0)
                return (0, "No Roblox windows — CASCADE first.");

            string user = recipientUsername.Trim();
            int done = 0;

            foreach (var layout in layouts)
            {
                if (ct.IsCancellationRequested) break;
                progress?.Report($"Account {done + 1}/{layouts.Count}: spawn…");
                await RunOnWindowAsync(layout, spawn, ct);

                progress?.Report($"Account {done + 1}/{layouts.Count}: walking…");
                await RunOnWindowAsync(layout, walk, ct);

                progress?.Report($"Account {done + 1}/{layouts.Count}: open mailbox…");
                await RunOnWindowAsync(layout, open, ct);

                progress?.Report($"Account {done + 1}/{layouts.Count}: gem amount…");
                await RunOnWindowAsync(layout, gemMacro, ct);

                string note = RandomNoteService.Generate();
                progress?.Report($"Account {done + 1}/{layouts.Count}: type {user}…");
                await GameAutomationService.RunStepsOnWindowAsync(
                    layout.Hwnd, layout.ClientWidth, layout.ClientHeight,
                    new[] { new MacroStep { Kind = MacroStepKind.TypeText, Text = user, DelayMs = 500 } },
                    gemMacro.SpeedMultiplier, ct);

                progress?.Report($"Account {done + 1}/{layouts.Count}: note…");
                await RunOnWindowAsync(layout, noteTap!, ct);
                await GameAutomationService.RunStepsOnWindowAsync(
                    layout.Hwnd, layout.ClientWidth, layout.ClientHeight,
                    new[] { new MacroStep { Kind = MacroStepKind.TypeText, Text = note, DelayMs = 500 } },
                    gemMacro.SpeedMultiplier, ct);

                progress?.Report($"Account {done + 1}/{layouts.Count}: send…");
                await RunOnWindowAsync(layout, confirm!, ct);

                done++;
                await Task.Delay(300, ct);
            }

            return (done, "");
        }

        private static async Task RunOnWindowAsync(
            RobloxWindowLayout layout, GameMacro macro, CancellationToken ct)
        {
            await GameAutomationService.RunStepsOnWindowAsync(
                layout.Hwnd, layout.ClientWidth, layout.ClientHeight,
                macro.Steps, macro.SpeedMultiplier, ct);
        }
    }
}
