using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using SciChart.Charting.Model.DataSeries;
using SciChart.Charting.Model.DataSeries.Heatmap2DArrayDataSeries;
using SciChart.Charting.ViewportManagers;
using SciChart.Charting.Visuals.Axes.LabelProviders;
using SciChart.Charting.Visuals.PointMarkers;
using SciChart.Charting.Visuals.RenderableSeries;
// ★ [추가] 렌더링 엔진 관련 네임스페이스

using SciChart.Drawing.Common;
using SciChart.Drawing.HighSpeedRasterizer;

using SciChart.Charting.Visuals.RenderableSeries;
// ★ [필수] 렌더링 엔진 관련 (패키지 설치 후 활성화됨)
using SciChart.Drawing.HighSpeedRasterizer; // CPU 렌더러
//using SciChart.Charting.Visuals.VisualXccelerator
using SciChart.Drawing.VisualXcceleratorRasterizer;
using SelfBI.Controls.Charts;
using SelfBI.Core.Messages;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using SciChart.Data.Numerics;


namespace SelfBI.Controls.ViewModels
{
    /// <summary>
    /// 개별 분석 차트의 데이터와 시각적 상태를 관리하는 ViewModel
    /// <para>
    /// SciChart의 RenderableSeries 관리 및 Atomic Swap 패턴을 통한 데이터 갱신 최적화 수행
    /// </para>
    /// </summary>
    public partial class AnalysisChartViewModel : ViewModelBase, IDisposable
    {
        // =====================================================================
        // Observable Properties
        // =====================================================================

        /// <summary>
        /// 차트에 표시될 렌더러블 시리즈(Line, Scatter, Heatmap 등) 컬렉션
        /// </summary>
        [ObservableProperty]
        private ObservableCollection<IRenderableSeries> _renderableSeries;

        /// <summary>
        /// X축 라벨 포맷(날짜, 숫자 등) 제어 제공자
        /// </summary>
        [ObservableProperty]
        private ILabelProvider _xAxisLabelProvider;

        /// <summary>
        /// X축 눈금(Ticks) 자동 계산 여부
        /// </summary>
        [ObservableProperty]
        private bool _xAxisAutoTicks = true;

        /// <summary>
        /// X축 주 눈금(Major Ticks) 간격 (AutoTicks false일 때 사용)
        /// </summary>
        [ObservableProperty]
        private double _xAxisMajorDelta = 1.0;

        /// <summary>
        /// X축 보조 눈금(Minor Ticks) 간격
        /// </summary>
        [ObservableProperty]
        private double _xAxisMinorDelta = 0.5;

        // =====================================================================
        // ★ [추가] Rendering Performance Options (GPU Acceleration)
        // =====================================================================

        /// <summary>
        /// 현재 적용된 렌더링 엔진 (CPU vs GPU). View의 RenderSurface에 바인딩됨.
        /// </summary>
        [ObservableProperty]
        private IRenderSurface _currentRenderSurface;

        /// <summary>
        /// GPU 가속 사용 여부 (MainViewModel에서 제어)
        /// </summary>
        [ObservableProperty]
        private bool _useGpuAcceleration;

        [ObservableProperty]
        private string _renderEngineName = "CPU (HighSpeedRasterizer)";

        [ObservableProperty]
        private bool _useAntiAliasing = false;

        [ObservableProperty]
        private bool _useResampling = true; // Default: Auto

        // =====================================================================
        // ★ Profiling (내부 렌더링/데이터 처리 프로파일링)
        // =====================================================================

        [ObservableProperty]
        private bool _isProfilingEnabled = true;

        [ObservableProperty]
        private long _lastBindMs;

        [ObservableProperty]
        private long _lastRenderMs;

        [ObservableProperty]
        private long _lastTotalMs;

        [ObservableProperty]
        private int _lastPointCount;

        [ObservableProperty]
        private double _fps;

        [ObservableProperty]
        private double _managedMemoryMb;

        [ObservableProperty]
        private DateTime _lastUpdatedAt;

        // FPS 계산용 (CompositionTarget.Rendering 기반)
        private int _frameCount;
        private readonly Stopwatch _fpsStopwatch = Stopwatch.StartNew();



        /// <summary>
        /// GPU 가속 옵션 변경 시 렌더러를 실시간으로 교체하는 로직
        /// </summary>
        partial void OnUseGpuAccelerationChanged(bool value)
        {
            Application.Current.Dispatcher.Invoke(() =>
            {
                try
                {
                    // 1. 기존 서피스 정리 (Dispose)
                    if (CurrentRenderSurface is IDisposable oldSurface)
                    {
                        oldSurface.Dispose();
                    }

                    if (value)
                    {
                        // ★ [수정] EnableForceWaitForGPU 옵션 제거 (최신 버전 호환)
                        // SciChart.DirectX 패키지가 정상 설치되었다면 아래 코드가 작동합니다.
                        CurrentRenderSurface = new VisualXcceleratorRenderSurface();
                        RenderEngineName = "GPU (VisualXccelerator / DirectX)";

                        Debug.WriteLine("GPU Acceleration Enabled (VisualXccelerator).");
                    }
                    else
                    {
                        // [OFF] CPU 고속 엔진 (HighSpeedRasterizer)
                        CurrentRenderSurface = new HighSpeedRenderSurface();
                        RenderEngineName = "CPU (HighSpeedRasterizer)";

                        Debug.WriteLine("GPU Acceleration Disabled (HighSpeedRasterizer).");
                    }
                }
                catch (Exception ex)
                {
                    // DirectX 라이브러리가 없거나 로드 실패 시 CPU 모드로 자동 전환                    
                    Debug.WriteLine($"[Render] GPU Init Failed: {ex.Message}");

                    _useGpuAcceleration = false;
                    CurrentRenderSurface = new HighSpeedRenderSurface();

                    RenderEngineName = "CPU (Fallback - GPU Failed)";
                }
            });
        }

        partial void OnUseAntiAliasingChanged(bool value) => UpdateRenderOptions();
        partial void OnUseResamplingChanged(bool value) => UpdateRenderOptions();

        // =====================================================================
        // Properties
        // =====================================================================

        /// <summary>
        /// 차트 고유 식별 ID (메시징 및 바인딩 대상 식별용)
        /// </summary>
        public Guid ChartId
        {
            get; set;
        }

        /// <summary>
        /// 차트의 줌(Zoom), 팬(Pan) 및 표시 영역 관리자
        /// </summary>
        public IViewportManager ViewportManager { get; } = new DefaultViewportManager();

        // =====================================================================
        // Constructor
        // =====================================================================

        /// <summary>
        /// AnalysisChartViewModel 인스턴스 초기화 (기본값: Line 차트)
        /// </summary>
        public AnalysisChartViewModel()
        {
            _renderableSeries = new ObservableCollection<IRenderableSeries>();

            // ★ [추가] 초기 렌더링 엔진 설정 (기본값: CPU 모드)
            _currentRenderSurface = new HighSpeedRenderSurface();
            _useGpuAcceleration = false;

            // ★ 프로파일링 기본값
            _isProfilingEnabled = true;
            _fps = 0;
            _lastPointCount = 0;
            _lastBindMs = 0;
            _lastRenderMs = 0;
            _lastTotalMs = 0;
            _managedMemoryMb = GetManagedMemoryMb();

            // FPS 측정 (차트별로 내부에서 바로 확인)
            Application.Current.Dispatcher.Invoke(() =>
            {
                CompositionTarget.Rendering -= OnCompositionRendering; // 중복 방지
                CompositionTarget.Rendering += OnCompositionRendering;
            });

            // UI 스레드에서 초기 차트 생성
            Application.Current.Dispatcher.Invoke(() =>
            {
                CreateChart("Line");
            });
        }

        private void UpdateRenderOptions()
        {
            if (RenderableSeries == null)
                return;

            // 이미 생성된 시리즈들의 속성을 즉시 변경
            foreach (var series in RenderableSeries)
            {
                if (series is BaseRenderableSeries baseSeries)
                {
                    baseSeries.AntiAliasing = UseAntiAliasing;
                    baseSeries.ResamplingMode = UseResampling ? ResamplingMode.Auto : ResamplingMode.None;
                }
            }
        }

        private void OnCompositionRendering(object sender, EventArgs e)
        {
            if (!IsProfilingEnabled)
                return;

            _frameCount++;
            var elapsed = _fpsStopwatch.ElapsedMilliseconds;
            if (elapsed < 1000)
                return;

            // 1초 단위로 FPS 계산
            double fps = elapsed > 0 ? (_frameCount * 1000.0) / elapsed : 0;
            _frameCount = 0;
            _fpsStopwatch.Restart();

            // UI 바인딩 갱신
            Fps = fps;
            ManagedMemoryMb = GetManagedMemoryMb();
        }

        private static double GetManagedMemoryMb()
        {
            return Math.Round(GC.GetTotalMemory(false) / 1024.0 / 1024.0, 1);
        }

        public void Dispose()
        {
            try
            {
                Application.Current?.Dispatcher?.Invoke(() =>
                {
                    CompositionTarget.Rendering -= OnCompositionRendering;

                    // ★ [핵심 수정] 뷰모델이 죽을 때도 렌더러를 확실히 정리
                    if (CurrentRenderSurface is IDisposable surface)
                    {
                        surface.Dispose();
                    }
                });
            }
            catch { }
        }

        // =====================================================================
        // Data Update Methods (Atomic Swap Optimization)
        // =====================================================================

        /// <summary>
        /// XY 차트(Line, Scatter, Bar) 데이터 비동기 갱신
        /// <para>
        /// <b>Atomic Swap 패턴:</b>
        /// 1. 백그라운드에서 새 DataSeries 생성 및 데이터 주입
        /// 2. UI 스레드에서 참조 교체 (즉시 반영)
        /// 3. 기존 DataSeries 명시적 Dispose (LOH 메모리 누수 방지)
        /// </para>
        /// </summary>
        /// <param name="xValues">X축 데이터 (Float 배열)</param>
        /// <param name="yValues">Y축 데이터 (Float 배열)</param>
        /// <param name="xLabels">X축 라벨 (범주형 데이터용)</param>
        /// <param name="useOptimization">최적화 로직(Atomic Swap) 사용 여부</param>
        /// <returns>데이터 바인딩(bind) 및 렌더링(render) 소요 시간 튜플</returns>
        public async Task<(long bind, long render)> UpdateData(IList<float> xValues, IList<float> yValues, List<string> xLabels, bool useOptimization)
        {
            long bindMs = 0;
            long renderMs = 0;

            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                // [Step 1] Data Binding (메모리 할당)
                // UI 분리 상태에서 독립적인 DataSeries 생성
                var swBind = Stopwatch.StartNew();

                // 1. 새로운 DataSeries 생성 (메모리 내 작업, UI 영향 없음)
                var newDataSeries = new XyDataSeries<float, float> { SeriesName = "Data", AcceptsUnsortedData = true };

                if (xValues != null && xValues.Count > 0)
                {
                    newDataSeries.Append(xValues, yValues);
                }

                swBind.Stop();
                bindMs = swBind.ElapsedMilliseconds;

                // 2. 렌더링 시작 (참조 교체)
                var swRender = Stopwatch.StartNew();

                // ★ [수정] X축 라벨 설정 부분 (모든 라벨 표시 로직 강화)
                if (xLabels != null && xLabels.Count > 0)
                {
                    XAxisLabelProvider = new StringLabelProvider(xLabels);
                    XAxisAutoTicks = false;      // 자동 눈금 끄기
                    XAxisMajorDelta = 1.0;       // 주 눈금 간격 1로 고정 (모든 값 표시)
                    XAxisMinorDelta = 0.5;       // 보조 눈금
                }
                else
                {
                    XAxisLabelProvider = new NumericLabelProvider();
                    XAxisAutoTicks = true;       // 숫자인 경우 자동 눈금 사용
                }

                if (useOptimization)
                {
                    // 1. 기존 DataSeries 목록 임시 보관
                    // Atomic Swap 패턴
                    var oldDataSeriesList = new List<IDataSeries>();
                    foreach (var s in RenderableSeries)
                    {
                        if (s.DataSeries != null)
                        {
                            oldDataSeriesList.Add(s.DataSeries);
                        }
                    }

                    // 2. 참조 교체 (즉시 반영, 깜빡임 방지)
                    foreach (var s in RenderableSeries)
                    {
                        s.DataSeries = newDataSeries;
                    }

                    // 3. 기존 리소스 해제 (메모리 관리)
                    foreach (var old in oldDataSeriesList)
                    {
                        if (old != newDataSeries)
                        {
                            old.Clear();
                            if (old is IDisposable d)
                            {
                                d.Dispose();
                            }
                        }
                    }
                }
                else
                {
                    // [Legacy Mode] Null 초기화 후 재할당 (깜빡임 발생)
                    foreach (var s in RenderableSeries)
                    {
                        s.DataSeries = null;
                    }
                    foreach (var s in RenderableSeries)
                    {
                        s.DataSeries = newDataSeries;
                    }
                }

                // 줌 범위 조정
                ViewportManager.ZoomExtents();

                swRender.Stop();
                renderMs = swRender.ElapsedMilliseconds;

                // ★ Profiling snapshot
                LastBindMs = bindMs;
                LastRenderMs = renderMs;
                LastTotalMs = bindMs + renderMs;
                LastPointCount = xValues?.Count ?? 0;
                LastUpdatedAt = DateTime.Now;
                ManagedMemoryMb = Math.Round(GC.GetTotalMemory(false) / 1024.0 / 1024.0, 1);
            });

            return (bindMs, renderMs);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="xValues"></param>
        /// <param name="yValues"></param>
        /// <param name="xLabelFactory"></param>
        /// <param name="useOptimization"></param>
        /// <param name="labelCacheSize"></param>
        /// <returns></returns>
        public async Task<(long bind, long render)> UpdateData(IList<float> xValues, IList<float> yValues, Func<int, string> xLabelFactory, bool useOptimization, int labelCacheSize = 2000)
        {
            long bindMs = 0;
            long renderMs = 0;

            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                var swBind = Stopwatch.StartNew();

                var newDataSeries = new XyDataSeries<float, float>
                {
                    SeriesName = "Data",
                    AcceptsUnsortedData = true
                };

                if (xValues != null && xValues.Count > 0)
                {
                    newDataSeries.Append(xValues, yValues);
                }

                swBind.Stop();
                bindMs = swBind.ElapsedMilliseconds;

                var swRender = Stopwatch.StartNew();

                // Lazy LabelProvider 적용
                if (xLabelFactory != null)
                {
                    XAxisLabelProvider = new LazyCompositeLabelProvider(xLabelFactory, labelCacheSize);
                    XAxisAutoTicks = false;
                    XAxisMajorDelta = 1.0;
                    XAxisMinorDelta = 1.0;
                }
                else
                {
                    XAxisLabelProvider = new NumericLabelProvider();
                    XAxisAutoTicks = true;
                }

                if (useOptimization)
                {
                    var oldDataSeriesList = new List<IDataSeries>();
                    foreach (var s in RenderableSeries)
                    {
                        if (s.DataSeries != null)
                        {
                            oldDataSeriesList.Add(s.DataSeries);
                        }
                    }

                    foreach (var s in RenderableSeries)
                    {
                        s.DataSeries = newDataSeries;
                    }

                    foreach (var old in oldDataSeriesList)
                    {
                        if (!ReferenceEquals(old, newDataSeries))
                        {
                            old.Clear();
                            if (old is IDisposable d)
                            {
                                d.Dispose();
                            }
                        }
                    }
                }
                else
                {
                    foreach (var s in RenderableSeries)
                    {
                        s.DataSeries = null;
                    }

                    foreach (var s in RenderableSeries)
                    {
                        s.DataSeries = newDataSeries;
                    }
                }

                ViewportManager.ZoomExtents();

                swRender.Stop();
                renderMs = swRender.ElapsedMilliseconds;
            });

            return (bindMs, renderMs);
        }


        /// <summary>
        /// 히트맵(Heatmap) 차트 데이터 비동기 갱신
        /// </summary>
        /// <param name="densityGrid">2D 밀도 데이터 배열</param>
        /// <param name="xStart">X축 시작 값</param>
        /// <param name="xStep">X축 간격</param>
        /// <param name="yStart">Y축 시작 값</param>
        /// <param name="yStep">Y축 간격</param>
        /// <param name="useOptimization">최적화 사용 여부</param>
        public async Task<(long bind, long render)> UpdateHeatmap(double[,] densityGrid, double xStart, double xStep, double yStart, double yStep, bool useOptimization)
        {
            long bindMs = 0;
            long renderMs = 0;

            await Application.Current.Dispatcher.InvokeAsync(async () =>
            {
                // [Step 1] 데이터 준비
                var swBind = Stopwatch.StartNew();
                var newHeatmapSeries = new UniformHeatmapDataSeries<double, double, double>(densityGrid, xStart, xStep, yStart, yStep);
                swBind.Stop();
                bindMs = swBind.ElapsedMilliseconds;

                // [Step 2] 렌더링 업데이트
                var swRender = Stopwatch.StartNew();

                if (RenderableSeries.FirstOrDefault() is FastUniformHeatmapRenderableSeries heatmap)
                {
                    if (useOptimization)
                    {
                        // [Optimized] 참조 교체 및 기존 해제
                        var oldSeries = heatmap.DataSeries;
                        heatmap.DataSeries = newHeatmapSeries;

                        if (oldSeries != null && oldSeries != newHeatmapSeries)
                        {
                            oldSeries.Clear();
                            if (oldSeries is IDisposable d)
                            {
                                d.Dispose();
                            }
                        }
                    }
                    else
                    {
                        // [Legacy] 깜빡임 발생 모드
                        heatmap.DataSeries = null;
                        await Task.Delay(10);
                        heatmap.DataSeries = newHeatmapSeries;
                    }

                    // 컬러맵 범위 자동 조정 (0 ~ Max)
                    double maxVal = 1;
                    foreach (var v in densityGrid)
                    {
                        if (v > maxVal)
                        {
                            maxVal = v;
                        }
                    }

                    heatmap.ColorMap = new SciChart.Charting.Visuals.RenderableSeries.HeatmapColorPalette
                    {
                        Minimum = 0,
                        Maximum = maxVal,
                        GradientStops = new ObservableCollection<GradientStop>
                        {
                            new GradientStop(Colors.DarkBlue, 0),
                            new GradientStop(Colors.Red, 1)
                        }
                    };
                }

                ViewportManager.ZoomExtents();
                swRender.Stop();
                renderMs = swRender.ElapsedMilliseconds;

                // ★ Profiling snapshot
                LastBindMs = bindMs;
                LastRenderMs = renderMs;
                LastTotalMs = bindMs + renderMs;
                LastPointCount = densityGrid?.Length ?? 0;
                LastUpdatedAt = DateTime.Now;
                ManagedMemoryMb = Math.Round(GC.GetTotalMemory(false) / 1024.0 / 1024.0, 1);
            });

            return (bindMs, renderMs);
        }

        // =====================================================================
        // Chart Type Management
        // =====================================================================

        /// <summary>
        /// 차트 타입 변경 (UI 바인딩용) 및 변경 메시지 전송
        /// </summary>
        /// <param name="type">변경할 차트 타입 (Line, Bar, Scatter, Heatmap)</param>
        [RelayCommand]
        public void SwitchChartType(string type)
        {
            Application.Current.Dispatcher.Invoke(() =>
            {
                CreateChart(type);
            });
            WeakReferenceMessenger.Default.Send(new ChartTypeChangedMessage(type, ChartId));
        }

        /// <summary>
        /// 지정된 타입의 RenderableSeries 생성 및 초기화
        /// (호환 가능한 기존 데이터 유지)
        /// </summary>
        /// <param name="type">차트 타입 문자열</param>
        public void CreateChart(string type)
        {
            var oldSeries = RenderableSeries.FirstOrDefault();
            IDataSeries oldData = oldSeries?.DataSeries;

            RenderableSeries.Clear();
            IRenderableSeries newSeries = null;

            var currentResampling = UseResampling ? ResamplingMode.Auto : ResamplingMode.None;

            switch (type)
            {
                case "Heatmap":
                    newSeries = new FastUniformHeatmapRenderableSeries { Opacity = 0.9 };
                    break;
                case "Bar":
                    newSeries = new FastColumnRenderableSeries();
                    break;
                case "Line":
                    // ★ [성능 튜닝] 리샘플링 Auto + 안티앨리어싱 Off + 두께 1
                    newSeries = new FastLineRenderableSeries()
                    {
                        StrokeThickness = 1,
                        AntiAliasing = UseAntiAliasing,     // ★ [변경] 설정값 적용
                        ResamplingMode = currentResampling  // ★ [변경] 설정값 적용
                    };
                    break;
                case "Scatter":
                    newSeries = new XyScatterRenderableSeries
                    {
                        // 산점도 역시 데이터가 많으면 Resampling 켜는 게 좋음
                        ResamplingMode = currentResampling, // ★ [변경] 설정값 적용 (None 권장)

                        PointMarker = new EllipsePointMarker
                        {
                            Width = 5,
                            Height = 5,
                            Fill = Colors.Orange
                        }
                    };
                    break;
            }

            if (newSeries != null)
            {
                // Heatmap 제외, 기존 XY 데이터 호환 시 재사용
                if (type != "Heatmap" && oldData is XyDataSeries<float, float>)
                {
                    newSeries.DataSeries = oldData;
                }

                RenderableSeries.Add(newSeries);
            }
        }
    }
}
