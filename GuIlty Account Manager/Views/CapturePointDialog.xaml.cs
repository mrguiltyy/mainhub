using System.Windows;
using System.Windows.Threading;
using GuIltyAccountManager.Models;
using GuIltyAccountManager.Services;

namespace GuIltyAccountManager.Views
{
    public partial class CapturePointDialog : Window
    {
        public MacroStep? CapturedStep { get; private set; }
        private int _remaining;

        public CapturePointDialog(string instruction, int seconds = 3)
        {
            InitializeComponent();
            StepText.Text = instruction;
            _remaining    = seconds;
            CountdownText.Text = seconds.ToString();
        }

        protected override void OnContentRendered(System.EventArgs e)
        {
            base.OnContentRendered(e);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (_, _) =>
            {
                _remaining--;
                if (_remaining > 0)
                {
                    CountdownText.Text = _remaining.ToString();
                    return;
                }

                timer.Stop();
                CountdownText.Text = "✓";
                CapturedStep = GameAutomationService.CaptureClickAtCursor();
                DialogResult = CapturedStep != null;
                Close();
            };
            timer.Start();
        }

        public static MacroStep? Capture(Window owner, string instruction, int seconds = 3)
        {
            var dlg = new CapturePointDialog(instruction, seconds) { Owner = owner };
            dlg.ShowDialog();
            return dlg.CapturedStep;
        }
    }
}
