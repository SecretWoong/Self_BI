using SelfBI.App.ViewModels;
using System.Windows;
using System.Windows.Controls.Primitives;
namespace SelfBI.App
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
        }
        private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
        {
            if (sender is Thumb thumb && thumb.DataContext is ChartContainerViewModel vm)
            {
                vm.Width = Math.Max(300, vm.Width + e.HorizontalChange);
                vm.Height = Math.Max(200, vm.Height + e.VerticalChange);
            }
        }
        private void LogResize_DragDelta(object sender, DragDeltaEventArgs e)
        {
            double newHeight = LogContentGrid.Height - e.VerticalChange;
            LogContentGrid.Height = Math.Max(100, Math.Min(800, newHeight));
        }
    }
}
