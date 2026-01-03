using SelfBI.Controls.ViewModels.Filters;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
namespace SelfBI.Controls.Filters
{
    public partial class FilterPanelView : UserControl
    {
        public FilterPanelView()
        {
            InitializeComponent();
        }
        
        /// <summary>
        /// RangeSlider 조작이 끝났을 때(MouseUp) 호출됩니다.
        /// 빈번한 쿼리 실행을 방지하기 위해 드래그 중에는 필터링하지 않고, 놓았을 때만 수행합니다.
        /// </summary>
        private void OnRangeSliderMouseUp(object sender, MouseButtonEventArgs e)
        {
            // RangeSlider 또는 그 내부 요소를 통해 ViewModel에 접근
            if (sender is FrameworkElement element && element.DataContext is RangeFilterViewModel vm)
            //if (sender is Slider slider && slider.DataContext is RangeFilterViewModel vm)
            {
                vm.CommitFilter();
            }
        }
    }
}
