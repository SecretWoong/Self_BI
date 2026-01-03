using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;

namespace SelfBI.Controls.ViewModels.Filters
{
    public partial class FilterPanelViewModel : ViewModelBase
    {
        [ObservableProperty]
        private ObservableCollection<FilterBaseViewModel> filters;

        public FilterPanelViewModel()
        {
            filters = new ObservableCollection<FilterBaseViewModel>();
        }
    }
}
