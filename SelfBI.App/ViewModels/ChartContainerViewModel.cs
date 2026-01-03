using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using SelfBI.Controls.ViewModels;
using SelfBI.Core.Messages;
using SelfBI.Core.Services;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace SelfBI.App.ViewModels
{
    /// <summary>
    /// 차트 컨테이너의 로직을 담당합니다. 
    /// 데이터 로드, 축 설정 관리, A/B 메모리 테스트 연동, 강제 GC 호출 등을 수행합니다.
    /// </summary>
    public partial class ChartContainerViewModel : ObservableObject, IDisposable
    {
        // =========================================================
        // [Services & Fields]
        // =========================================================
        private readonly DataService _dataService;
        private readonly QueryBuilder _queryBuilder;
        private CancellationTokenSource _debounceCts;

        public Guid Id { get; } = Guid.NewGuid();
        public MainViewModel ParentVM
        {
            get; set;
        }

        // =========================================================
        // [Observable Properties] UI State
        // =========================================================

        [ObservableProperty]
        private AnalysisChartViewModel chartVM;

        [ObservableProperty]
        private string title;

        [ObservableProperty]
        private bool isBusy;

        [ObservableProperty]
        private double width = 500;

        [ObservableProperty]
        private double height = 350;

        // --- Data Source Configuration ---

        [ObservableProperty]
        private ObservableCollection<string> tableList;

        [ObservableProperty]
        private string selectedTable;

        [ObservableProperty]
        private ObservableCollection<string> columnList;

        // --- Chart Type Configuration ---

        [ObservableProperty]
        private ObservableCollection<string> chartTypes = new ObservableCollection<string>
        {
            "Line", "Bar", "Scatter", "Heatmap"
        };

        [ObservableProperty]
        private string selectedChartType = "Line";

        // --- Axis Configuration ---

        [ObservableProperty]
        private ObservableCollection<AxisPartViewModel> xAxisParts;

        [ObservableProperty]
        private ObservableCollection<AxisPartViewModel> yAxisParts;

        // =========================================================
        // [Constructors]
        // =========================================================

        public ChartContainerViewModel(DataService ds, QueryBuilder qb, string title, bool useGpu, bool useAntia, bool useResamp)
            : this(ds, qb, title, ds.GetTableNames().FirstOrDefault(), "Line", "Age", "Salary", "SUM", useGpu, useAntia, useResamp)
        {
        }

        // Fix: 생성자에서 중복 축 생성 방지를 위해 초기화 로직 세분화
        public ChartContainerViewModel(
            DataService ds,
            QueryBuilder qb,
            string title,
            string tableName,
            string chartType,
            string xCol,
            string yCol,
            string agg,
            bool useGpu, bool useAntia, bool useResamp)
        {
            _dataService = ds;
            _queryBuilder = qb;
            Title = title;

            // 차트 뷰모델 초기화
            ChartVM = new AnalysisChartViewModel()
            {
                ChartId = this.Id,
                UseGpuAcceleration = useGpu,
                UseAntiAliasing = useAntia,
                UseResampling = useResamp
            };

            // 컬렉션 초기화
            XAxisParts = new ObservableCollection<AxisPartViewModel>();
            YAxisParts = new ObservableCollection<AxisPartViewModel>();
            TableList = new ObservableCollection<string>(_dataService.GetTableNames());

            // 이벤트 핸들러 및 메신저 등록
            RegisterEvents();

            selectedTable = tableName;

            // ★ 핵심: 프로퍼티(SelectedTable)가 아닌 필드(selectedTable)에 직접 할당
            // 이유: 프로퍼티에 넣으면 OnSelectedChartTypeChanged가 트리거되어 CreateChart가 두 번 실행됨
            SelectedChartType = chartType;

            // 컬럼 목록 로드
            var cols = _dataService.GetColumns(tableName);
            ColumnList = new ObservableCollection<string>(cols);

            // 사용자가 요청한 초기 축 설정 적용
            XAxisParts.Add(new AxisPartViewModel(xCol, "None"));
            YAxisParts.Add(new AxisPartViewModel(yCol, agg));

            // 차트 렌더러 생성
            ChartVM.CreateChart(chartType);
        }

        private void RegisterEvents()
        {
            XAxisParts.CollectionChanged += OnAxisPartsCollectionChanged;
            YAxisParts.CollectionChanged += OnAxisPartsCollectionChanged;

            // 테이블 변경 메시지 수신 (데이터 로드 시 목록 갱신)
            WeakReferenceMessenger.Default.Register<TableChangedMessage>(this, (r, m) =>
            {
                var newTables = _dataService.GetTableNames();
                TableList = new ObservableCollection<string>(newTables);

                if (!string.IsNullOrEmpty(SelectedTable) && newTables.Contains(SelectedTable))
                {
                    // 현재 선택된 테이블이 여전히 유효함
                }
                else if (newTables.Count > 0)
                {
                    SelectedTable = newTables[0];
                }
            });

            // 차트 타입 변경 메시지 수신 (ContextMenu 등에서 변경 시)
            WeakReferenceMessenger.Default.Register<ChartTypeChangedMessage>(this, (r, m) =>
            {
                if (m.TargetId == this.Id)
                {
                    SelectedChartType = m.Value;
                    _ = RequestRefresh("차트 타입 변경");
                }
            });
        }

        // =========================================================
        // [Event Handlers] Property Changes
        // =========================================================

        /// <summary>
        /// 사용자가 UI에서 콤보박스로 테이블을 변경했을 때만 호출됩니다.
        /// </summary>
        partial void OnSelectedTableChanged(string value)
        {
            if (string.IsNullOrEmpty(value))
                return;

            var cols = _dataService.GetColumns(value);
            ColumnList = new ObservableCollection<string>(cols);

            // 테이블 변경 시 축 구성을 초기화하고 기본값(0, 1번 컬럼)을 설정
            XAxisParts.Clear();
            YAxisParts.Clear();

            if (cols.Count >= 2)
            {
                XAxisParts.Add(new AxisPartViewModel(cols[0], "None"));
                YAxisParts.Add(new AxisPartViewModel(cols[1], "SUM"));
            }

            _ = RequestRefresh("데이터 소스 변경");
        }

        partial void OnSelectedChartTypeChanged(string value)
        {
            ChartVM.CreateChart(value);
        }

        private void OnAxisPartsCollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            // 새로 추가된 항목에 대해 PropertyChanged 이벤트 생성
            if (e.NewItems != null)
            {
                foreach (AxisPartViewModel item in e.NewItems)
                {
                    item.PropertyChanged += OnAxisPartPropertyChanged;
                }
            }

            // 제거된 항목은 이벤트 해제
            if (e.OldItems != null)
            {
                foreach (AxisPartViewModel item in e.OldItems)
                {
                    item.PropertyChanged -= OnAxisPartPropertyChanged;
                }
            }

            string axisType = sender == XAxisParts ? "X축" : "Y축";
            _ = RequestRefresh($"{axisType} 구성 변경");
        }

        private void OnAxisPartPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (sender is AxisPartViewModel)
            {
                string propKor = e.PropertyName == "ColumnName" ? "컬럼" : "집계 함수";
                _ = RequestRefresh($"축 {propKor} 변경");
            }
        }

        // =========================================================
        // [Commands]
        // =========================================================

        [RelayCommand]
        public void AddXAxisPart()
        {
            if (ColumnList.Count > 0)
            {
                XAxisParts.Add(new AxisPartViewModel(ColumnList[0], "None"));
            }
        }

        [RelayCommand]
        public void AddYAxisPart()
        {
            if (ColumnList.Count > 1)
            {
                YAxisParts.Add(new AxisPartViewModel(ColumnList[1], "SUM"));
            }
        }

        [RelayCommand]
        public void RemoveAxisPart(AxisPartViewModel p)
        {
            if (XAxisParts.Contains(p))
            {
                XAxisParts.Remove(p);
            }

            if (YAxisParts.Contains(p))
            {
                YAxisParts.Remove(p);
            }
        }

        [RelayCommand]
        public void Close()
        {
            ParentVM?.DashboardItems.Remove(this);
            this.Dispose();
        }

        // =========================================================
        // [Core Logic] Data Refresh & Query Execution
        // =========================================================

        /// <summary>
        /// 데이터 갱신 요청을 처리합니다. (Debounce 적용)
        /// </summary>
        public async Task<bool> RequestRefresh(string context = "데이터 갱신", string batchId = null)
        {
            _debounceCts?.Cancel();
            _debounceCts = new CancellationTokenSource();

            try
            {
                // BatchId가 없으면(사용자 조작) 300ms 딜레이를 주어 과도한 갱신 방지
                if (batchId == null)
                {
                    await Task.Delay(300, _debounceCts.Token);
                }

                if (_debounceCts.Token.IsCancellationRequested)
                {
                    return false;
                }

                ParentVM?.AddLog(new LogEntry
                {
                    BatchId = batchId,
                    Chart = Title,
                    Source = SelectedTable,
                    Action = $"[{context}] 시작",
                    Details = "작업 대기열 진입"
                });

                await RefreshAsync(ParentVM?.GetCurrentFilters(), _debounceCts.Token, context, batchId);
                return true;
            }
            catch (TaskCanceledException)
            {
                return false;
            }
            catch (Exception ex)
            {
                ParentVM?.AddLog(new LogEntry
                {
                    Chart = Title,
                    Source = SelectedTable,
                    Action = "오류 발생",
                    Details = ex.Message,
                    LogColor = "#FF5555"
                });
                return false;
            }
        }

        public async Task RefreshAsync(List<FilterCondition> filters, CancellationToken token, string context, string batchId)
        {
            // 필수 조건 검사
            if (XAxisParts.Count == 0 || YAxisParts.Count == 0 || string.IsNullOrEmpty(SelectedTable))
            {
                return;
            }

            // ★ [수정] 다중 X축 지원을 위해 QueryColumn 리스트로 변환
            var xCols = XAxisParts.Select(p => new QueryColumn(p.ColumnName, p.Aggregation)).ToList();
            var yCol = YAxisParts[0].ColumnName;
            var agg = YAxisParts[0].Aggregation;

            IsBusy = true;
            try
            {
                if (SelectedChartType == "Heatmap")
                {
                    // 히트맵은 구조상 X축 1개만 사용하므로 첫번째 컬럼명만 전달
                    await ExecuteHeatmapLogic(SelectedTable, xCols[0].Name, yCol, filters, token, context, batchId);
                }
                else
                {
                    // ★ [수정] 일반 차트는 다중 X축(List<QueryColumn>)을 전달
                    await ExecuteNormalLogic(SelectedTable, xCols, yCol, agg, filters, token, context, batchId);
                }
            }
            finally
            {
                IsBusy = false;
            }
        }


        private async Task ExecuteNormalLogic_f(string table, List<QueryColumn> xCols, string yCol, string agg, List<FilterCondition> filters, CancellationToken token, string context, string batchId)
        {
            // [1] 전체 트랜잭션 시작
            var swTotal = Stopwatch.StartNew();

            // [2] 쿼리 빌드 및 준비 시간 측정 (SQL 생성)
            var swPrep = Stopwatch.StartNew();
            string sql = _queryBuilder.BuildQuery(table, xCols, yCol, filters, agg);

            if (token.IsCancellationRequested)
                return;
            swPrep.Stop();

            // [3] 데이터 조회 시간 측정 (DuckDB)
            var swQuery = Stopwatch.StartNew();
            var ds = await Task.Run(() => _dataService.ExecuteQuery(sql), token);
            swQuery.Stop();

            // [4] 필터 문자열 생성 시간 측정 (메타데이터)
            var swFilterStr = Stopwatch.StartNew();
            string filterDetails = GetFilterLogString(filters, table);
            string logDetail = string.IsNullOrEmpty(filterDetails) ? "전체 데이터 조회" : $"필터 적용: {filterDetails}";
            swFilterStr.Stop();

            if (ds == null)
            {
                return;
            }

            long bindMs = 0, renderMs = 0;
            float[] xData = null;
            float[] yData = null;
            List<string> labels = null;

            // [5] 데이터 변환 시간 측정 (Arrow -> Chart Arrays)
            var swProcess = Stopwatch.StartNew();

            // ArrowDataSet에서 컬럼 추출 및 라벨 병합
            await Task.Run(() =>
            {
                // 루프 돌기 전에 취소되었는지 확인
                if (token.IsCancellationRequested)
                    return;

                // X축 데이터: 단순히 0, 1, 2... 인덱스를 사용 (라벨로 매핑)
                xData = new float[ds.RowCount];
                for (int i = 0; i < ds.RowCount; i++)
                {
                    xData[i] = i;
                }

                // Y축 데이터: Y값 혹은 집계된 Y값 가져오기
                if (ds.NumericColumns.ContainsKey(QueryBuilder.Y_ALIAS))
                {
                    yData = ds.NumericColumns[QueryBuilder.Y_ALIAS];
                }

                // ★ [변경] 라벨 생성 로직 (Spotfire 스타일 계층 구조: Child\nParent)
                labels = new List<string>(ds.RowCount);
                var sb = new StringBuilder();

                for (int i = 0; i < ds.RowCount; i++)
                {
                    // 대량 반복문 내부에서 취소 체크
                    token.ThrowIfCancellationRequested();

                    sb.Clear();

                    // 컬럼들을 순회하며 하나의 문자열로 합침 (예: "1분기\n2024")
                    // 역순(j--)으로 돌리는 이유는 보통 [상위그룹]이 리스트 뒤쪽에 오거나,
                    // StringLabelProvider가 처리하는 순서(Child -> Parent)에 맞추기 위함입니다.
                    for (int j = xCols.Count - 1; j >= 0; j--)
                    {
                        // 쿼리에서 Alias가 적용되었을 수 있으므로 QueryColumn 정보 활용
                        // QueryBuilder에서 함수가 적용되면 컬럼명이 바뀔 수 있으나(예: YEAR(Date)),
                        // 현재 DataService는 원본 컬럼명을 Alias 없이 리턴할 수도 있음.
                        // 하지만 QueryBuilder가 SELECT Func(Col) 했으므로, DuckDB 결과 컬럼명은 Func(Col) 형태일 것임.
                        // DataService.ExecuteQuery가 컬럼명을 어떻게 파싱하는지에 따라 다르지만,
                        // 안전하게 순서(Index) 기반으로 가져오거나 이름을 맞춰야 함.

                        // 여기서는 간단하게 QueryBuilder가 생성한 이름 로직을 따라감
                        // 만약 함수가 있다면 "Func(Col)" 형태, 아니면 "Col" 형태
                        string colKey = xCols[j].Aggregation == "None" || string.IsNullOrEmpty(xCols[j].Aggregation)
                                        ? xCols[j].Name
                                        : $"{xCols[j].Aggregation}({xCols[j].Name})";

                        // DuckDB 결과에서 해당 컬럼 찾기 (따옴표 제거 등 필요할 수 있음)
                        // DataService가 컬럼명을 그대로 반환한다고 가정
                        string val = "";

                        // 키가 정확하지 않을 경우를 대비해 단순 이름으로도 시도
                        if (!ds.NumericColumns.ContainsKey(colKey) && !ds.StringLabels.ContainsKey(colKey))
                        {
                            colKey = xCols[j].Name;
                        }

                        if (ds.StringLabels.ContainsKey(colKey) && ds.NumericColumns.ContainsKey(colKey))
                        {
                            int idx = (int)ds.NumericColumns[colKey][i];
                            var l = ds.StringLabels[colKey];
                            val = (idx >= 0 && idx < l.Count) ? l[idx] : idx.ToString();
                        }
                        else if (ds.NumericColumns.ContainsKey(colKey))
                        {
                            val = ds.NumericColumns[colKey][i].ToString();
                        }

                        // 줄바꿈 문자로 계층 구분
                        if (j < xCols.Count - 1)
                            sb.Append("\n");
                        sb.Append(val);
                    }
                    labels.Add(sb.ToString());
                }
            }, token);
            swProcess.Stop();

            // A/B Testing Flag 확인
            bool useOpt = ParentVM?.UseMemoryOptimization ?? true;

            // [6] 차트 시각화 (Binding + Rendering)
            if (xData != null && yData != null && !token.IsCancellationRequested)
            {
                // 내부에서 Binding 및 Rendering 시간 측정됨
                var res = await ChartVM.UpdateData(xData, yData, labels, useOpt);
                bindMs = res.bind;
                renderMs = res.render;
            }

            // 4. 리소스 정리 (즉시 참조 해제)
            ds = null;
            xData = null;
            yData = null;
            labels = null;

            swTotal.Stop();

            // 5. [Option] 강제 GC (메모리 테스트용)
            if (useOpt)
            {
                await Task.Run(() => ForceGcCleanup());
            }

            long mem = Process.GetCurrentProcess().WorkingSet64 / 1024 / 1024;
            ParentVM?.UpdatePerformanceStats(Fmt(swQuery.ElapsedMilliseconds), Fmt(renderMs));

            string color = swTotal.ElapsedMilliseconds > 1000 ? "#FFD700" : "#D4D4D4";
            string baseDetails = useOpt ? "Optimized" : "Legacy";

            // ★ [로그 생성] 타이트하게 측정된 각 단계별 시간을 표시
            // ProcessTime = 순수 데이터 가공(Arrow Loop) + 쿼리 빌드 + 필터스트링 생성
            long totalProcessMs = swProcess.ElapsedMilliseconds + swPrep.ElapsedMilliseconds + swFilterStr.ElapsedMilliseconds;
            long totalAssignMs = bindMs + renderMs;

            // 상세 내역에 데이터 변환 시간(Conv)과 필터 생성 시간(Filt)을 명시하여 병목 파악 지원
            string detailedInfo = $"{baseDetails} | Conv:{swProcess.ElapsedMilliseconds}ms, Filt:{swFilterStr.ElapsedMilliseconds}ms | {logDetail}";

            ParentVM?.AddLog(new LogEntry
            {
                BatchId = batchId,
                Chart = Title,
                Source = table,
                Action = $"[{context}] 완료",
                Duration = Fmt(swTotal.ElapsedMilliseconds),

                // [Query] 순수 DB 시간
                QueryTime = Fmt(swQuery.ElapsedMilliseconds),

                // [Process] 데이터 변환 + 로직 준비 시간
                ProcessTime = Fmt(totalProcessMs),

                // [Assign] 차트 시각화 시간
                AssignTime = Fmt(totalAssignMs),

                MemoryUsage = $"{mem} MB",
                Details = detailedInfo,
                LogColor = color,
                FontWeight = "Bold"
            });
        }


        private async Task ExecuteNormalLogic(string table, List<QueryColumn> xCols, string yCol, string agg, List<FilterCondition> filters, CancellationToken token, string context, string batchId)
        {
            var swTotal = Stopwatch.StartNew();

            // [Prep] SQL Build
            var swPrep = Stopwatch.StartNew();
            string sql = _queryBuilder.BuildQuery(table, xCols, yCol, filters, agg);

            if (token.IsCancellationRequested)
            {
                return;
            }
            swPrep.Stop();

            // [Query] DuckDB
            var swQuery = Stopwatch.StartNew();
            var ds = await Task.Run(() => _dataService.ExecuteQuery(sql), token);
            swQuery.Stop();

            // [Filter String]
            var swFilterStr = Stopwatch.StartNew();
            string filterDetails = GetFilterLogString(filters, table);
            string logDetail = string.IsNullOrEmpty(filterDetails) ? "전체 데이터 조회" : $"필터 적용: {filterDetails}";
            swFilterStr.Stop();

            if (ds == null)
            {
                return;
            }

            if (ds.RowCount == 0)
            {
                ParentVM?.AddLog(new LogEntry
                {
                    BatchId = batchId,
                    Chart = Title,
                    Source = table,
                    Action = "데이터 없음",
                    Details = "조회 결과가 비어있음",
                    LogColor = "#AAAAAA"
                });
                return;
            }

            long bindMs = 0, renderMs = 0;
            float[] xData = null;
            float[] yData = null;
            List<string> labels = null;

            // [Process] Arrow -> Arrays + Labels
            var swProcess = Stopwatch.StartNew();

            // 라벨 키(컬럼명) 해석은 루프 밖에서 1회만
            // - QueryBuilder가 SELECT에 넣은 표현식(예: YEAR(Date))은 ds의 컬럼명으로 그대로 들어올 수 있음
            // - 네 모델(QueryColumn)에 Aggregation이 "None"이거나 비어있으면 그냥 Name
            // - 그 외는 $"{Agg}({Name})" 를 1차 키로 보고, 없으면 Name으로 fallback
            var resolvedKeys = new string[xCols.Count];
            for (int j = 0; j < xCols.Count; j++)
            {
                string primary =
                    string.IsNullOrEmpty(xCols[j].Aggregation) || xCols[j].Aggregation.Equals("None", StringComparison.OrdinalIgnoreCase)
                        ? xCols[j].Name
                        : $"{xCols[j].Aggregation}({xCols[j].Name})";

                string fallback = xCols[j].Name;

                // ds에 실제 존재하는 키로 확정 (NumericColumns 또는 StringLabels 중 하나라도 있으면 OK)
                bool hasPrimary = ds.NumericColumns.ContainsKey(primary) || ds.StringLabels.ContainsKey(primary);
                bool hasFallback = ds.NumericColumns.ContainsKey(fallback) || ds.StringLabels.ContainsKey(fallback);

                if (hasPrimary)
                {
                    resolvedKeys[j] = primary;
                }
                else if (hasFallback)
                {
                    resolvedKeys[j] = fallback;
                }
                else
                {
                    // 최후: 그래도 primary로 두고 진행 (값이 빈 문자열로 나올 수 있음)
                    resolvedKeys[j] = primary;
                }
            }

            await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();

                // X축은 index 기반
                xData = new float[ds.RowCount];
                for (int i = 0; i < ds.RowCount; i++)
                {
                    xData[i] = i;
                }

                // Y축
                if (ds.NumericColumns.TryGetValue(QueryBuilder.Y_ALIAS, out var yArr))
                {
                    yData = yArr;
                }

                // 라벨(Spotfire-style): "Child\nParent" (역순으로 쌓기)
                labels = new List<string>(ds.RowCount);
                var sb = new StringBuilder(128);

                for (int i = 0; i < ds.RowCount; i++)
                {
                    // 대량 반복문: 취소 체크
                    if ((i & 1023) == 0)
                    {
                        token.ThrowIfCancellationRequested();
                    }

                    sb.Clear();

                    //역순: 마지막 축(보통 상위)을 아래쪽 라인으로 가게 하려면,
                    // StringLabelProvider 처리와 맞추기 위해 기존대로 역순 유지
                    for (int j = resolvedKeys.Length - 1; j >= 0; j--)
                    {
                        string key = resolvedKeys[j];
                        string val = "";

                        if (ds.StringLabels.TryGetValue(key, out var labelList) && ds.NumericColumns.TryGetValue(key, out var idxArr))
                        {
                            int idx = (int)idxArr[i];
                            val = (idx >= 0 && idx < labelList.Count) ? labelList[idx] : idx.ToString();
                        }
                        else if (ds.NumericColumns.TryGetValue(key, out var numArr))
                        {
                            val = numArr[i].ToString();
                        }

                        if (j < resolvedKeys.Length - 1)
                        {
                            sb.Append('\n');
                        }
                        sb.Append(val);
                    }

                    labels.Add(sb.ToString());
                }

            }, token);

            swProcess.Stop();

            bool useOpt = ParentVM?.UseMemoryOptimization ?? true;

            // [Assign/Render]
            if (xData != null && yData != null && !token.IsCancellationRequested)
            {
                var res = await ChartVM.UpdateData(xData, yData, labels, useOpt);
                bindMs = res.bind;
                renderMs = res.render;
            }

            // cleanup
            ds = null;
            xData = null;
            yData = null;
            labels = null;

            swTotal.Stop();

            if (useOpt)
            {
                await Task.Run(() => ForceGcCleanup());
            }

            long mem = Process.GetCurrentProcess().WorkingSet64 / 1024 / 1024;
            ParentVM?.UpdatePerformanceStats(Fmt(swQuery.ElapsedMilliseconds), Fmt(renderMs));

            string color = swTotal.ElapsedMilliseconds > 1000 ? "#FFD700" : "#D4D4D4";
            string baseDetails = useOpt ? "Optimized" : "Legacy";

            long totalProcessMs = swProcess.ElapsedMilliseconds + swPrep.ElapsedMilliseconds + swFilterStr.ElapsedMilliseconds;
            long totalAssignMs = bindMs + renderMs;

            string detailedInfo = $"{baseDetails} | Conv:{swProcess.ElapsedMilliseconds}ms, Filt:{swFilterStr.ElapsedMilliseconds}ms | {logDetail}";

            ParentVM?.AddLog(new LogEntry
            {
                BatchId = batchId,
                Chart = Title,
                Source = table,
                Action = $"[{context}] 완료",
                Duration = Fmt(swTotal.ElapsedMilliseconds),
                QueryTime = Fmt(swQuery.ElapsedMilliseconds),
                ProcessTime = Fmt(totalProcessMs),
                AssignTime = Fmt(totalAssignMs),
                MemoryUsage = $"{mem} MB",
                Details = detailedInfo,
                LogColor = color,
                FontWeight = "Bold"
            });
        }


        private async Task ExecuteHeatmapLogic(string table, string colX, string colY, List<FilterCondition> filters, CancellationToken token, string context, string batchId)
        {
            var swTotal = Stopwatch.StartNew();

            // [1] 준비 (Range Check + SQL Build)
            var swPrep = Stopwatch.StartNew();
            var (minX, maxX) = _dataService.GetColumnRange(table, colX);
            var (minY, maxY) = _dataService.GetColumnRange(table, colY);
            int res = 200;
            string sql = _queryBuilder.BuildHeatmapQuery(table, colX, colY, minX, maxX, minY, maxY, res, filters);
            if (token.IsCancellationRequested)
                return;
            swPrep.Stop();

            // [2] DB 조회
            var swQuery = Stopwatch.StartNew();
            var ds = await Task.Run(() => _dataService.ExecuteQuery(sql), token);
            swQuery.Stop();

            // [3] 필터 문자열
            var swFilterStr = Stopwatch.StartNew();
            string filterDetails = GetFilterLogString(filters, table);
            string logDetail = string.IsNullOrEmpty(filterDetails) ? "전체 히트맵 집계" : $"필터 적용: {filterDetails}";
            swFilterStr.Stop();

            if (ds == null)
                return;

            // [4] 데이터 가공 (Grid 생성)
            var swProcess = Stopwatch.StartNew();
            double[,] grid = new double[res, res];
            await Task.Run(() =>
            {
                if (ds.NumericColumns.TryGetValue("XIdx", out var xs) &&
                    ds.NumericColumns.TryGetValue("YIdx", out var ys) &&
                    ds.NumericColumns.TryGetValue("Density", out var vs))
                {
                    for (int i = 0; i < ds.RowCount; i++)
                    {
                        // 반복문 취소 체크
                        if (i % 1000 == 0 && token.IsCancellationRequested)
                            return;

                        int x = (int)xs[i];
                        int y = (int)ys[i];
                        if (x >= 0 && x < res && y >= 0 && y < res)
                        {
                            grid[y, x] = (double)vs[i];
                        }
                    }
                }
            }, token);
            swProcess.Stop();

            if (token.IsCancellationRequested)
                return;

            // 참조 해제
            ds = null;
            double xStep = (maxX - minX) / res;
            double yStep = (maxY - minY) / res;

            bool useOpt = ParentVM?.UseMemoryOptimization ?? true;

            // 차트 업데이트
            var resTime = await ChartVM.UpdateHeatmap(grid, minX, xStep == 0 ? 1 : xStep, minY, yStep == 0 ? 1 : yStep, useOpt);

            grid = null;

            swTotal.Stop();

            if (useOpt)
            {
                await Task.Run(() => ForceGcCleanup());
            }

            long mem = Process.GetCurrentProcess().WorkingSet64 / 1024 / 1024;
            ParentVM?.UpdatePerformanceStats(Fmt(swQuery.ElapsedMilliseconds), Fmt(resTime.render));

            string color = swTotal.ElapsedMilliseconds > 1000 ? "#FFD700" : "#D4D4D4";

            // 시간 합산
            long totalProcessMs = swProcess.ElapsedMilliseconds + swPrep.ElapsedMilliseconds + swFilterStr.ElapsedMilliseconds;
            long totalAssignMs = resTime.bind + resTime.render;

            string baseDetails = useOpt ? "Optimized (Heatmap)" : "Legacy (Heatmap)";
            string detailedInfo = $"{baseDetails} | Conv:{swProcess.ElapsedMilliseconds}ms | {logDetail}";

            ParentVM?.AddLog(new LogEntry
            {
                BatchId = batchId,
                Chart = Title,
                Source = table,
                Action = $"[{context}] 완료",
                Duration = Fmt(swTotal.ElapsedMilliseconds),
                QueryTime = Fmt(swQuery.ElapsedMilliseconds),
                ProcessTime = Fmt(totalProcessMs),
                AssignTime = Fmt(totalAssignMs),
                MemoryUsage = $"{mem} MB",
                Details = detailedInfo,
                LogColor = color,
                FontWeight = "Bold"
            });
        }

        // =========================================================
        // [Helpers]
        // =========================================================

        private string Fmt(long ms) => TimeSpan.FromMilliseconds(ms).ToString(@"mm\:ss\:fff");

        /// <summary>
        /// LOH(Large Object Heap) 파편화를 줄이기 위한 강제 GC 수행
        /// (벤치마크 정확도 향상 목적)
        /// </summary>
        private void ForceGcCleanup()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        /// <summary>
        /// 필터링될 항목 
        /// 예: "나이: 20~30, 지역: 서울, 부산"
        /// </summary>
        private string GetFilterLogString(List<FilterCondition> filters, string tableName)
        {
            if (filters == null || filters.Count == 0)
                return "";

            // 현재 테이블에 해당하는 필터만 추출
            var myFilters = filters.Where(f => f.TableName == tableName).ToList();
            if (myFilters.Count == 0)
                return "";

            var sb = new StringBuilder();

            foreach (var f in myFilters)
            {
                if (sb.Length > 0)
                    sb.Append(", ");

                if (f is RangeFilterCondition r)
                {
                    sb.Append($"{r.ColumnName}: {r.Min:0.##}~{r.Max:0.##}");
                }
                else if (f is CategoryFilterCondition c)
                {
                    if (c.SelectedValues != null && c.SelectedValues.Count > 0)
                    {
                        // 너무 길면 3개까지만 표시하고 나머지는 외 n건 처리
                        if (c.SelectedValues.Count > 3)
                        {
                            var preview = string.Join(",", c.SelectedValues.Take(3));
                            sb.Append($"{c.ColumnName}: [{preview} 외 {c.SelectedValues.Count - 3}건]");
                        }
                        else
                        {
                            sb.Append($"{c.ColumnName}: [{string.Join(",", c.SelectedValues)}]");
                        }
                    }
                }
            }

            return sb.ToString();
        }

        public void Dispose()
        {
            WeakReferenceMessenger.Default.UnregisterAll(this);

            // ★ 차트 VM 리소스 정리 (Rendering 이벤트 구독 해제 등)
            try
            {
                if (ChartVM is IDisposable d)
                {
                    d.Dispose();
                }
            }
            catch { }

            foreach (var item in XAxisParts)
            {
                item.PropertyChanged -= OnAxisPartPropertyChanged;
            }

            foreach (var item in YAxisParts)
            {
                item.PropertyChanged -= OnAxisPartPropertyChanged;
            }

            XAxisParts.CollectionChanged -= OnAxisPartsCollectionChanged;
            YAxisParts.CollectionChanged -= OnAxisPartsCollectionChanged;

            XAxisParts.Clear();
            YAxisParts.Clear();

            _debounceCts?.Cancel();
        }
    }
}
