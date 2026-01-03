using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Win32;
using SciChart.Charting.Visuals;
using SelfBI.App.Views;
using SelfBI.Controls.ViewModels; // ★ [추가] StatusPanelViewModel 사용을 위해 추가
using SelfBI.Controls.ViewModels.Filters;
using SelfBI.Core.Messages;
using SelfBI.Core.Services;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Timers;
using System.Windows;

namespace SelfBI.App.ViewModels
{
    /// <summary>
    /// 애플리케이션의 메인 비즈니스 로직을 담당하는 최상위 ViewModel
    /// <para>
    /// 전역 상태(Busy Indicator, 로그), 데이터 서비스 연동, 차트 대시보드 관리, 필터링 로직 등을 총괄함
    /// </para>
    /// </summary>
    public partial class MainViewModel : ObservableObject
    {
        // =========================================================
        // [Services & Fields]
        // =========================================================
        private readonly DataService _dataService;
        private readonly QueryBuilder _queryBuilder;
        private readonly System.Timers.Timer _logFlushTimer;

        // 로그 시스템용 필드 (Thread-Safe Queue 사용)
        private int _logCounter = 0;
        private readonly ConcurrentQueue<LogEntry> _pendingLogs = new ConcurrentQueue<LogEntry>();
        private readonly List<LogEntry> _allLogs;

        // =========================================================
        // [Observable Properties] Global State
        // =========================================================

        /// <summary>
        /// 좌측 패널의 필터 목록을 관리하는 ViewModel
        /// </summary>
        [ObservableProperty]
        private FilterPanelViewModel filterPanelVM;

        /// <summary>
        /// 우측 상태 패널을 관리하는 ViewModel
        /// </summary>
        [ObservableProperty]
        private StatusPanelViewModel statusPanelVM; // ★ [변경] 개별 프로퍼티 대신 ViewModel 사용

        /// <summary>
        /// 하단 패널에 표시될 로그 엔트리 컬렉션 (UI 바인딩용)
        /// </summary>
        [ObservableProperty]
        private ObservableCollection<LogEntry> logEntries;

        /// <summary>
        /// 중앙 대시보드에 표시될 차트 컨테이너 목록
        /// </summary>
        [ObservableProperty]
        private ObservableCollection<ChartContainerViewModel> dashboardItems;

        // --- Status Bar Properties ---
        // ★ [변경] StatusPanelViewModel로 이관되어 기존 개별 프로퍼티 제거됨 (DataSizeText, StatusRows 등)

        /// <summary>
        /// 로그 검색어 (변경 시 필터링 즉시 적용)
        /// </summary>
        [ObservableProperty]
        private string _searchText;

        // --- UI Blocking & Busy Indicator ---

        /// <summary>
        /// 전역 로딩 상태 (True일 경우 UI 조작 차단)
        /// </summary>
        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(LoadFileCommand))]
        [NotifyCanExecuteChangedFor(nameof(AddChartCommand))]
        [NotifyCanExecuteChangedFor(nameof(ClearLogsCommand))]
        [NotifyCanExecuteChangedFor(nameof(ExportLogsCommand))]
        private bool _isGlobalBusy;

        /// <summary>
        /// 로딩 화면에 표시될 메시지
        /// </summary>
        [ObservableProperty] private string _busyMessage = "Processing...";

        /// <summary>
        /// 데이터 로드 전략 (0: Disk, 1: Memory, 2: Direct Read)
        /// </summary>
        [ObservableProperty] private int _loadStrategy = 0;

        /// <summary>
        /// 메모리 최적화 사용 여부 (Atomic Swap 등)
        /// </summary>
        [ObservableProperty] private bool _useMemoryOptimization = true;

        // ★ [추가] GPU 가속 전역 설정 프로퍼티
        /// <summary>
        /// GPU 가속(DirectX) 사용 여부
        /// 체크박스 변경 시 모든 차트에 즉시 반영됨
        /// </summary>
        [ObservableProperty]
        private bool _useGpuAcceleration = false;

        [ObservableProperty]
        private bool _useAntiAliasing = false; // Default: Off

        [ObservableProperty]
        private bool _useResampling = true;    // Default: On (Auto)

        /// <summary>
        /// GPU 옵션이 변경되면 모든 차트의 렌더링 엔진을 교체합니다.
        /// </summary>
        partial void OnUseGpuAccelerationChanged(bool value)
        {
            if (DashboardItems == null)
                return;

            foreach (var item in DashboardItems)
            {
                // 각 차트의 ViewModel에 접근하여 설정 변경
                if (item.ChartVM != null)
                {
                    item.ChartVM.UseGpuAcceleration = value;
                }
            }

            AddLog(new LogEntry
            {
                Chart = "시스템",
                Action = "렌더러 변경",
                Details = value ? "GPU 가속 활성화 (VisualXccelerator)" : "CPU 모드 전환 (HighSpeed)",
                LogColor = value ? "#00BFFF" : "#D4D4D4"
            });
        }

        partial void OnUseAntiAliasingChanged(bool value)
        {
            if (DashboardItems == null)
                return;
            foreach (var item in DashboardItems)
            {
                if (item.ChartVM != null)
                    item.ChartVM.UseAntiAliasing = value;
            }
            AddLog(new LogEntry { Chart = "시스템", Action = "옵션 변경", Details = $"AntiAliasing: {value}" });
        }

        partial void OnUseResamplingChanged(bool value)
        {
            if (DashboardItems == null)
                return;
            foreach (var item in DashboardItems)
            {
                if (item.ChartVM != null)
                    item.ChartVM.UseResampling = value;
            }
            AddLog(new LogEntry { Chart = "시스템", Action = "옵션 변경", Details = $"Resampling Mode: {(value ? "Auto" : "None")}" });
        }

        /// <summary>
        /// UI 상호작용 가능 여부 (Busy 상태가 아닐 때 True)
        /// </summary>
        public bool CanInteract => !IsGlobalBusy;

        // =========================================================
        // [Constructor]
        // =========================================================

        /// <summary>
        /// MainViewModel 생성자
        /// <para>
        /// 서비스 초기화, 타이머 설정, 메시지 수신 등록 등을 수행함
        /// </para>
        /// </summary>
        public MainViewModel()
        {
            //SciChart dreamfactory trial Key 적용
            try
            {
                string licensePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "DevResources\\SciChartKey.txt");
                if (File.Exists(licensePath))
                {
                    string licenseKey = File.ReadAllText(licensePath).Trim();
                    SciChartSurface.SetRuntimeLicenseKey(licenseKey);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"아이쿠야 라이선스 문제가 있네요!\r\n{ex.ToString()}");
            }

            // 서비스 및 컬렉션 초기화
            _dataService = new DataService();
            _queryBuilder = new QueryBuilder();

            FilterPanelVM = new FilterPanelViewModel();
            StatusPanelVM = new StatusPanelViewModel(); // ★ [추가] StatusPanel 초기화
            LogEntries = new ObservableCollection<LogEntry>();
            _allLogs = new List<LogEntry>();
            DashboardItems = new ObservableCollection<ChartContainerViewModel>();

            // 로그 배치 처리를 위한 타이머 설정 (UI 스레드 부하 감소 목적)
            // 100ms마다 큐에 쌓인 로그를 한 번에 처리함
            _logFlushTimer = new System.Timers.Timer(100);
            _logFlushTimer.Elapsed += OnLogFlushTimerElapsed;
            _logFlushTimer.AutoReset = true;
            _logFlushTimer.Start();

            // 메시지 수신 등록
            RegisterMessages();

            // 초기 상태 설정
            RefreshAllFilters();
            UpdateDataSize("MyData");
        }

        /// <summary>
        /// Messenger를 통한 이벤트 수신 등록
        /// </summary>
        private void RegisterMessages()
        {
            // 필터 변경 메시지 수신 (Targeted Refresh)
            // 특정 테이블의 필터가 변경되었을 때, 해당 테이블을 사용하는 차트만 갱신함
            WeakReferenceMessenger.Default.Register<FilterChangedMessage>(this, async (r, m) =>
            {
                if (IsGlobalBusy)
                {
                    return;
                }

                try
                {
                    string batchId = Guid.NewGuid().ToString().Substring(0, 8).ToUpper();
                    var tasks = new List<Task<bool>>();
                    var swBatch = Stopwatch.StartNew();

                    int targetCount = 0;

                    // 변경된 테이블을 사용하는 차트만 선별하여 병렬 갱신 요청
                    foreach (var chart in DashboardItems)
                    {
                        if (chart.SelectedTable == m.TableName)
                        {
                            tasks.Add(chart.RequestRefresh("필터 변경", batchId));
                            targetCount++;
                        }
                    }

                    if (targetCount > 0)
                    {

                        // 비동기 흐름이 UI 스레드를 기다리지 않고 즉시 다음 라인 실행 하도록 코드 수정
                        bool[] results = await Task.WhenAll(tasks).ConfigureAwait(false);
                        //bool[] results = await Task.WhenAll(tasks);
                        swBatch.Stop();

                        int successCount = results.Count(b => b);
                        AddLog(new LogEntry
                        {
                            BatchId = batchId,
                            Chart = "시스템",
                            Source = m.TableName,
                            Action = "필터 적용",
                            Duration = TimeSpan.FromMilliseconds(swBatch.ElapsedMilliseconds).ToString(@"mm\:ss\:fff"),
                            Details = $"타겟 차트 {targetCount}개 갱신 완료",
                            LogColor = successCount == targetCount ? "#BA55D3" : "#FFA500",
                            FontWeight = "Bold"
                        });
                    }
                }
                catch (Exception ex)
                {
                    AddLog(new LogEntry
                    {
                        Chart = "시스템",
                        Source = "메신저",
                        Action = "치명적 오류",
                        Details = ex.Message,
                        LogColor = "#FF0000",
                        FontWeight = "Bold"
                    });
                }
            });
        }

        // =========================================================
        // [Logging System]
        // =========================================================

        /// <summary>
        /// 시스템 로그를 추가함 (Thread-Safe)
        /// <para>
        /// 실제 UI 갱신은 타이머에 의해 주기적으로 수행됨
        /// </para>
        /// </summary>
        /// <param name="entry">로그 엔트리 객체</param>
        public void AddLog(LogEntry entry)
        {
            // 현재 로드 전략 기록
            entry.Strategy = LoadStrategy switch
            {
                0 => "Disk",
                1 => "Memory",
                2 => "Direct",
                _ => "Unknown"
            };

            // 로그 번호 채번 (Atomic Increment)
            int no = System.Threading.Interlocked.Increment(ref _logCounter);
            entry.No = no;

            _pendingLogs.Enqueue(entry);
        }

        /// <summary>
        /// 로그 플러시 타이머 핸들러
        /// <para>
        /// 대기 큐에 쌓인 로그들을 꺼내 UI 컬렉션에 일괄 추가함
        /// </para>
        /// </summary>
        private void OnLogFlushTimerElapsed(object sender, ElapsedEventArgs e)
        {
            if (_pendingLogs.IsEmpty)
            {
                return;
            }

            var newLogs = new List<LogEntry>();
            while (_pendingLogs.TryDequeue(out var log))
            {
                newLogs.Add(log);
            }

            if (newLogs.Count == 0)
            {
                return;
            }

            // UI 스레드에서 컬렉션 업데이트
            Application.Current.Dispatcher.InvokeAsync(() =>
            {
                foreach (var log in newLogs)
                {
                    _allLogs.Insert(0, log);
                }

                ApplyLogFilter();
            });
        }

        /// <summary>
        /// 검색어 변경 시 필터링 적용
        /// </summary>
        partial void OnSearchTextChanged(string value) => ApplyLogFilter();

        /// <summary>
        /// 검색어에 따라 로그 목록 필터링
        /// </summary>
        private void ApplyLogFilter()
        {
            if (string.IsNullOrWhiteSpace(SearchText))
            {
                if (LogEntries.Count != _allLogs.Count)
                {
                    LogEntries = new ObservableCollection<LogEntry>(_allLogs);
                }
            }
            else
            {
                var filtered = _allLogs.Where(l =>
                    (l.Chart?.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (l.Action?.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (l.Details?.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ?? false));

                LogEntries = new ObservableCollection<LogEntry>(filtered);
            }
        }

        // =========================================================
        // [Commands] User Interactions
        // =========================================================

        /// <summary>
        /// 모든 로그를 삭제하고 초기화함
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanInteract))]
        public void ClearLogs()
        {
            // 1. 원본 데이터 저장소 비우기
            _allLogs.Clear();

            // 2. UI 바인딩 데이터 비우기
            LogEntries.Clear();

            // 3. 로그 카운터 초기화
            _logCounter = 0;

            // 4. 대기 큐 잔여 데이터 제거 (데이터 버림)
            while (_pendingLogs.TryDequeue(out _))
            {
                // Do nothing
            }
        }

        /// <summary>
        /// 현재 로그를 CSV 파일로 내보냄
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanInteract))]
        public void ExportLogs()
        {
            var sfd = new SaveFileDialog { Filter = "CSV File|*.csv", FileName = "SelfBI_Performance_Log.csv" };

            if (sfd.ShowDialog() == true)
            {
                var sb = new StringBuilder();
                // ★ [변경] CSV 헤더 수정 (Process, Assign)
                sb.AppendLine("No,Strategy,BatchId,Chart,Source,Action,Duration,Query,Process,Assign,Memory,Details");

                foreach (var log in _allLogs.OrderBy(l => l.No))
                {
                    sb.AppendLine($"{log.No},{log.Strategy},{log.BatchId},{log.Chart},{log.Source},{log.Action},{log.Duration},{log.QueryTime},{log.ProcessTime},{log.AssignTime},{log.MemoryUsage},\"{log.Details}\"");
                }

                File.WriteAllText(sfd.FileName, sb.ToString());

                AddLog(new LogEntry
                {
                    Chart = "시스템",
                    Action = "로그 내보내기",
                    Details = $"저장됨: {sfd.FileName}",
                    LogColor = "#00FF00"
                });
            }
        }

        /// <summary>
        /// 새 차트를 추가하기 위한 설정 팝업을 띄움
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanInteract))]
        public void AddChart()
        {
            var vm = new ChartConfigViewModel(_dataService);
            var win = new ChartConfigWindow { DataContext = vm, Owner = Application.Current.MainWindow };

            vm.CloseAction = () => win.Close();
            win.ShowDialog();

            if (vm.IsConfirmed)
            {
                var newChart = new ChartContainerViewModel(
                    _dataService,
                    _queryBuilder,
                    $"차트 {DashboardItems.Count + 1}",
                    vm.ResultTableName,
                    vm.ResultChartType,
                    vm.ResultXColumn,
                    vm.ResultYColumn,
                    vm.ResultAggregation,
                    UseGpuAcceleration, UseAntiAliasing, UseResampling)
                {
                    ParentVM = this
                };

                // ★ [추가] 새 차트 생성 시 현재 전역 GPU 설정을 적용
                // 생성자 안으로 이동
                //newChart.ChartVM.UseGpuAcceleration = UseGpuAcceleration;

                DashboardItems.Add(newChart);
                newChart.RequestRefresh("초기화");
            }
        }

        /// <summary>
        /// 외부 파일(CSV, Parquet)을 로드하여 DB에 등록함
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanInteract))]
        public async Task LoadFile()
        {
            var dlg = new OpenFileDialog { Filter = "Data|*.csv;*.parquet" };
            if (dlg.ShowDialog() != true)
            {
                return;
            }

            string fileName = Path.GetFileNameWithoutExtension(dlg.FileName);

            IsGlobalBusy = true;
            BusyMessage = "Initializing...";

            try
            {
                bool targetIsMemory = (LoadStrategy == 1);
                bool isView = (LoadStrategy == 2);

                // DB 모드 변경 필요 시 처리 (Disk <-> Memory)
                if (_dataService.IsMemoryMode != targetIsMemory)
                {
                    BusyMessage = "Switching Database Mode...";

                    foreach (var item in DashboardItems)
                    {
                        item.Dispose();
                    }

                    DashboardItems.Clear();
                    FilterPanelVM.Filters.Clear(); // 모드 변경 시 기존 필터 무효화

                    await Task.Run(() => _dataService.ResetConnection(targetIsMemory));

                    AddLog(new LogEntry
                    {
                        Chart = "시스템",
                        Source = "DB",
                        Action = "모드 전환",
                        Details = $"{(_dataService.IsMemoryMode ? "Memory" : "Disk")} Mode Activated",
                        LogColor = "#FFD700"
                    });
                }

                // ★ [수정] 파일 로드 시작 로그: 완료 로그와 동일한 색상/폰트 적용
                AddLog(new LogEntry
                {
                    Chart = "시스템",
                    Source = fileName,
                    Action = "파일 로드 시작",
                    Details = $"경로: {dlg.FileName}",
                    LogColor = "#00BFFF", // 로드 완료와 동일한 Cyan
                    FontWeight = "Bold"
                });

                // 파일 로드 수행 (비동기)
                await Task.Run(async () =>
                {
                    var swTotal = Stopwatch.StartNew();

                    // ★ [추가] 각 단계별 시간 합산용 변수
                    long totalQueryMs = 0;
                    long totalProcessMs = 0;

                    var swDb = Stopwatch.StartNew();

                    Application.Current.Dispatcher.Invoke(() => BusyMessage = $"Importing {fileName}...");

                    // DB Import
                    string realTableName = _dataService.LoadFile(dlg.FileName, isView);
                    swDb.Stop();

                    // ★ DB Import는 쿼리 시간이므로 합산
                    totalQueryMs += swDb.ElapsedMilliseconds;

                    string objType = isView ? "VIEW" : "TABLE";

                    AddLog(new LogEntry
                    {
                        Chart = "시스템",
                        Source = realTableName,
                        Action = "DB 가져오기",
                        Duration = Fmt(swDb.ElapsedMilliseconds),
                        QueryTime = Fmt(swDb.ElapsedMilliseconds),
                        Details = $"{objType} 생성 (Name: {realTableName})"
                    });

                    // 통계 및 필터 갱신 (UI 업데이트 포함)
                    await Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        BusyMessage = "Calculating Statistics...";

                        var swStats = Stopwatch.StartNew();
                        StatusPanelVM.LoadTime = Fmt(swTotal.ElapsedMilliseconds); // ★ [수정] StatusVM 사용
                        UpdateDataSize(realTableName);
                        swStats.Stop();

                        // ★ 통계 계산도 쿼리 실행이므로 합산
                        totalQueryMs += swStats.ElapsedMilliseconds;

                        AddLog(new LogEntry
                        {
                            Chart = "시스템",
                            Source = realTableName,
                            Action = "통계 계산",
                            Duration = Fmt(swStats.ElapsedMilliseconds),
                            QueryTime = Fmt(swStats.ElapsedMilliseconds),
                            Details = $"행: {StatusPanelVM.Rows}, 열: {StatusPanelVM.Columns}" // ★ [수정] StatusVM 참조
                        });

                        BusyMessage = "Updating Filters...";

                        var swFilter = Stopwatch.StartNew();
                        RefreshAllFilters(); // ★ 증분 업데이트 (기존 필터 유지)
                        swFilter.Stop();

                        // ★ 필터 갱신은 로직 처리이므로 Process 합산
                        totalProcessMs += swFilter.ElapsedMilliseconds;

                        AddLog(new LogEntry
                        {
                            Chart = "시스템",
                            Source = realTableName,
                            Action = "필터 갱신",
                            Duration = Fmt(swFilter.ElapsedMilliseconds),
                            ProcessTime = Fmt(swFilter.ElapsedMilliseconds),
                            Details = $"활성 필터: {FilterPanelVM.Filters.Count}개"
                        });
                    });

                    WeakReferenceMessenger.Default.Send(new TableChangedMessage("Loaded"));

                    swTotal.Stop();

                    long mem = Process.GetCurrentProcess().WorkingSet64 / 1024 / 1024;

                    // ★ [수정] 합산된 Query, Process 시간을 표시하고 Action 명칭을 '파일 로드 완료'로 통일
                    AddLog(new LogEntry
                    {
                        Chart = "시스템",
                        Source = realTableName,
                        Action = "파일 로드 완료", // 파일 로드 시작과 대칭
                        Duration = Fmt(swTotal.ElapsedMilliseconds),
                        QueryTime = Fmt(totalQueryMs),
                        ProcessTime = Fmt(totalProcessMs),
                        AssignTime = Fmt(0),
                        MemoryUsage = $"{mem} MB",
                        Details = "모든 단계 완료",
                        LogColor = "#00BFFF", // 파일 로드 시작과 동일한 Cyan
                        FontWeight = "Bold"
                    });
                });
            }
            catch (Exception ex)
            {
                AddLog(new LogEntry
                {
                    Chart = "시스템",
                    Action = "로드 실패",
                    Details = ex.Message,
                    LogColor = "#FF0000"
                });
            }
            finally
            {
                IsGlobalBusy = false;
            }
        }

        // =========================================================
        // [Helper Methods]
        // =========================================================

        /// <summary>
        /// 밀리초를 시:분:초:밀리초 형식 문자열로 포맷팅함
        /// </summary>
        private string Fmt(long ms) => TimeSpan.FromMilliseconds(ms).ToString(@"mm\:ss\:fff");

        /// <summary>
        /// 상태 표시줄의 쿼리/렌더링 시간 업데이트
        /// </summary>
        public void UpdatePerformanceStats(string qTime, string aTime) // rTime -> aTime
        {
            Application.Current.Dispatcher.InvokeAsync(() =>
            {
                StatusPanelVM.UpdatePerformance(qTime, aTime); // ★ [수정] StatusVM 사용
            });
        }

        /// <summary>
        /// 테이블의 행/열 개수 정보를 UI에 업데이트함
        /// </summary>
        private void UpdateDataSize(string tableName)
        {
            try
            {
                // ★ [수정] StatusVM 사용
                long rows = _dataService.GetRowCount(tableName);
                int cols = _dataService.GetColumns(tableName).Count;
                StatusPanelVM.UpdateDataSize(rows, cols);
            }
            catch
            {
                StatusPanelVM.ResetDataSize();
            }
        }

        /// <summary>
        /// 데이터 로드 시 필터 패널을 갱신함
        /// <para>
        /// 기존에 사용자가 설정해 둔 필터 값(Min/Max, 선택 항목 등)을 유지하기 위해
        /// '증분 업데이트(Incremental Update)' 방식을 사용함
        /// </para>
        /// </summary>
        private void RefreshAllFilters()
        {
            // 1. 현재 UI에 이미 생성된 필터들의 테이블 목록을 확보
            var existingTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in FilterPanelVM.Filters)
            {
                if (!existingTables.Contains(f.TableName))
                {
                    existingTables.Add(f.TableName);
                }
            }

            // 2. DB에 있는 모든 테이블 목록 조회
            var allTables = _dataService.GetTableNames();

            // 3. 'DB에는 있는데 UI에는 없는' 신규 테이블에 대해서만 필터를 생성
            foreach (var table in allTables)
            {
                if (existingTables.Contains(table))
                {
                    continue; // ★ 핵심: 기존 필터 보존
                }

                // 신규 테이블의 컬럼 정보를 읽어와서 필터 생성
                var cols = _dataService.GetColumns(table);

                foreach (var col in cols)
                {
                    if (_dataService.IsNumericColumn(table, col))
                    {
                        var (min, max) = _dataService.GetColumnRange(table, col);
                        FilterPanelVM.Filters.Add(new RangeFilterViewModel(table, col, min, max));
                    }
                    else
                    {
                        var vals = _dataService.GetDistinctValues(table, col);
                        if (vals.Count > 0)
                        {
                            FilterPanelVM.Filters.Add(new CategoryFilterViewModel(table, col, vals));
                        }
                    }
                }
            }
        }

        /// <summary>
        /// 현재 활성화된 필터 조건들을 DB 쿼리용 객체 리스트로 변환하여 반환함
        /// </summary>
        public List<FilterCondition> GetCurrentFilters()
        {
            var list = new List<FilterCondition>();

            foreach (var f in FilterPanelVM.Filters)
            {
                if (!f.IsActive)
                {
                    continue;
                }

                if (f is RangeFilterViewModel r)
                {
                    list.Add(new RangeFilterCondition
                    {
                        TableName = r.TableName,
                        ColumnName = r.ColumnName,
                        Min = r.SelectedMin,
                        Max = r.SelectedMax
                    });
                }
                else if (f is CategoryFilterViewModel c)
                {
                    var s = c.GetSelectedValues();

                    // 전체 선택이 아닐 경우에만 필터 조건으로 추가
                    if (s.Count < c.Items.Count)
                    {
                        list.Add(new CategoryFilterCondition
                        {
                            TableName = c.TableName,
                            ColumnName = c.ColumnName,
                            SelectedValues = s
                        });
                    }
                }
            }
            return list;
        }
    }
}
