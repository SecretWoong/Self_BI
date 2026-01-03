using Apache.Arrow;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SelfBI.Controls.ViewModels
{
    public partial class StatusPanelViewModel : ViewModelBase
    {
        [ObservableProperty]
        private string _rows = "-";

        [ObservableProperty]
        private string _columns = "-";

        [ObservableProperty]
        private string _loadTime = "-";

        [ObservableProperty]
        private string _queryTime = "-";

        [ObservableProperty]
        private string _assignTime = "-";

        public void UpdateDataSize(long rows, int cols)
        {
            Rows = $"{rows:N0}";
            Columns = $"{cols}";
        }

        public void ResetDataSize()
        {
            Rows = "-";
            Columns = "-";
        }

        public void UpdatePerformance(string qTime, string aTime)
        {
            QueryTime = qTime;
            AssignTime = aTime;
        }
    }
}
