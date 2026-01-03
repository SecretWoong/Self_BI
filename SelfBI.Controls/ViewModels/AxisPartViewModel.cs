using CommunityToolkit.Mvvm.ComponentModel;
namespace SelfBI.Controls.ViewModels
{
    public partial class AxisPartViewModel : ViewModelBase
    {
        [ObservableProperty][NotifyPropertyChangedFor(nameof(DisplayText))]
        private string _columnName;

        [ObservableProperty][NotifyPropertyChangedFor(nameof(DisplayText))]
        private string _aggregation = "None";

        public string DisplayText => (string.IsNullOrEmpty(Aggregation) || Aggregation == "None") ? ColumnName : $"{Aggregation}({ColumnName})";

        public AxisPartViewModel(string col, string agg = "None")
        {
            _columnName = col;
            _aggregation = agg;
        }
    }
}
