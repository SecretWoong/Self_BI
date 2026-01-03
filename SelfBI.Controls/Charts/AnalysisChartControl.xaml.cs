using SciChart.Charting;
using SciChart.Charting.Visuals;
using SciChart.Drawing.HighSpeedRasterizer;
using SciChart.Drawing.VisualXcceleratorRasterizer;
using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace SelfBI.Controls.Charts
{
    public partial class AnalysisChartControl : UserControl
    {
        public AnalysisChartControl()
        {
            InitializeComponent();
            this.DataContextChanged += OnDataContextChanged;
            this.Unloaded += (_, __) => DetachVm();
        }

        private INotifyPropertyChanged _vm;
        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            DetachVm();
            AttachVm(e.NewValue as INotifyPropertyChanged);
            // 최초 1회 적용
            ApplyVxOptionsFromVm();
        }
        private void AttachVm(INotifyPropertyChanged vm)
        {
            _vm = vm;
            if (_vm != null)
            {
                _vm.PropertyChanged += VmOnPropertyChanged;
            }
        }
        private void DetachVm()
        {
            if (_vm != null)
            {
                _vm.PropertyChanged -= VmOnPropertyChanged;
                _vm = null;
            }
        }
        private void VmOnPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            // VM의 UseGpuAcceleration 토글이 바뀔 때만 반영
            if (e.PropertyName == "UseGpuAcceleration")
            {
                ApplyVxOptionsFromVm();
            }
        }
        private void ApplyVxOptionsFromVm()
        {
            // VM 타입에 맞게 캐스팅 (네 프로젝트 네임스페이스 기준으로 수정)
            var vm = this.DataContext as SelfBI.Controls.ViewModels.AnalysisChartViewModel;
            if (vm == null || ChartSurface == null)
            {
                return;
            }
            // GPU ON일 때만 VisualXcceleratorEngine 옵션을 적용
            if (vm.UseGpuAcceleration)
            {
                // 엔진 ON (Attached property의 핵심)
                VisualXcceleratorEngine.SetIsEnabled(ChartSurface, true);
                // 네가 물어본 옵션들
                VisualXcceleratorEngine.SetEnableImpossibleMode(ChartSurface, true);
                VisualXcceleratorEngine.SetDowngradeWithoutException(ChartSurface, false);
                // 폴백은 CPU 렌더서피스로 지정 (HighSpeed 권장)
                VisualXcceleratorEngine.SetFallbackType(ChartSurface, typeof(HighSpeedRenderSurface));
            }
            else
            {
                // CPU 모드: 엔진 OFF + 옵션 클리어(안전)
                VisualXcceleratorEngine.SetIsEnabled(ChartSurface, false);
                // 옵션을 강제로 끄거나 기본값으로 되돌림
                VisualXcceleratorEngine.SetEnableImpossibleMode(ChartSurface, false);
                VisualXcceleratorEngine.SetDowngradeWithoutException(ChartSurface, true);
                // 폴백도 의미 없지만, 깔끔하게 기본으로
                VisualXcceleratorEngine.SetFallbackType(ChartSurface, typeof(HighSpeedRenderSurface));
            }
        }
    }
}
