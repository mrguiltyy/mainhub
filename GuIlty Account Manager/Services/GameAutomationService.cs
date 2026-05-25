using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GuIltyAccountManager.Models;

namespace GuIltyAccountManager.Services
{
    public static class GameAutomationService
    {
        public static bool IsRunning { get; private set; }

        public static MacroStep? CaptureClickAtCursor(bool rightClick = false)
        {
            var lead = WindowLayoutService.GetLeadWindow();
            if (lead == null) return null;

            if (!MultiInstanceService.TryGetCursorClientPosition(lead.Hwnd, out int cx, out int cy))
                return null;

            double relX = cx / (double)Math.Max(1, lead.ClientWidth - 1);
            double relY = cy / (double)Math.Max(1, lead.ClientHeight - 1);

            return new MacroStep
            {
                Kind  = rightClick ? MacroStepKind.RightClick : MacroStepKind.Click,
                RelX  = Math.Clamp(relX, 0, 1),
                RelY  = Math.Clamp(relY, 0, 1),
                Label = $"Click {relX:P0},{relY:P0}"
            };
        }

        public static async Task<(int windows, string error)> PlaySessionAsync(
            GameMacro macro,
            int loopCount = 1,
            bool loopForever = false,
            int pauseBetweenWindowsMs = 200,
            IProgress<string>? progress = null,
            CancellationToken ct = default)
        {
            IsRunning = true;
            try
            {
                var layouts = WindowLayoutService.ScanLayouts();
                if (layouts.Count == 0)
                    return (0, "No Roblox windows. Click CASCADE first.");
                if (macro.Steps.Count == 0)
                    return (0, "Nothing recorded — press RECORD first.");

                int loops = loopForever ? int.MaxValue : Math.Max(1, loopCount);
                int totalRuns = 0;

                for (int loop = 0; loop < loops && !ct.IsCancellationRequested; loop++)
                {
                    if (loops > 1 && !loopForever)
                        progress?.Report($"Loop {loop + 1}/{loopCount}…");

                    foreach (var layout in layouts)
                    {
                        if (ct.IsCancellationRequested) break;
                        progress?.Report($"Playing on window {layout.Index + 1}/{layouts.Count}…");
                        await RunStepsOnWindowAsync(
                            layout.Hwnd, layout.ClientWidth, layout.ClientHeight,
                            macro.Steps, macro.SpeedMultiplier, ct);
                        totalRuns++;
                        if (pauseBetweenWindowsMs > 0)
                            await Task.Delay(pauseBetweenWindowsMs, ct);
                    }
                }

                return (layouts.Count, "");
            }
            finally
            {
                IsRunning = false;
            }
        }

        public static async Task RunStepsOnWindowAsync(
            IntPtr hwnd, int clientW, int clientH,
            IEnumerable<MacroStep> steps, double speedMultiplier, CancellationToken ct)
        {
            foreach (var step in steps)
            {
                if (ct.IsCancellationRequested) break;
                await ExecuteStepAsync(hwnd, clientW, clientH, step, speedMultiplier, ct);
            }
        }

        private static async Task ExecuteStepAsync(
            IntPtr hwnd, int clientW, int clientH, MacroStep step,
            double speedMultiplier, CancellationToken ct)
        {
            int ScaleDelay(int ms) =>
                (int)Math.Max(0, ms / Math.Max(0.25, speedMultiplier));

            switch (step.Kind)
            {
                case MacroStepKind.Delay:
                    await Task.Delay(ScaleDelay(step.DelayMs), ct);
                    break;

                case MacroStepKind.Key:
                    await Task.Run(() => MultiInstanceService.SendKeyToWindow(hwnd, step.KeyVk), ct);
                    await Task.Delay(ScaleDelay(80), ct);
                    break;

                case MacroStepKind.Click:
                case MacroStepKind.RightClick:
                    int x = (int)(step.RelX * Math.Max(1, clientW - 1));
                    int y = (int)(step.RelY * Math.Max(1, clientH - 1));
                    bool right = step.Kind == MacroStepKind.RightClick;
                    await Task.Run(() =>
                        MultiInstanceService.SendFocusedClickToWindow(hwnd, x, y, right), ct);
                    await Task.Delay(ScaleDelay(200), ct);
                    break;

                case MacroStepKind.TypeText:
                    string text = ResolveText(step.Text);
                    await Task.Run(() => MultiInstanceService.SendTextToWindow(hwnd, text), ct);
                    await Task.Delay(ScaleDelay(step.DelayMs > 0 ? step.DelayMs : 400), ct);
                    break;
            }
        }

        private static string ResolveText(string template)
        {
            if (string.IsNullOrEmpty(template)) return RandomNoteService.Generate();
            return template
                .Replace("{random}", RandomNoteService.Generate(), StringComparison.OrdinalIgnoreCase)
                .Replace("{note}", RandomNoteService.Generate(), StringComparison.OrdinalIgnoreCase);
        }
    }
}
