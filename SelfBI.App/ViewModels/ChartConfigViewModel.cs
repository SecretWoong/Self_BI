using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SelfBI.Core.Services;
using System.Collections.ObjectModel;

namespace SelfBI.App.ViewModels
{
    public partial class ChartConfigViewModel : ObservableObject
    {
        private readonly DataService _dataService;

        // =========================================================
        // [Output Properties] 팝업 종료 후 반환할 결과값들
        // =========================================================
        public string ResultTableName
        {
            get; private set;
        }
        public string ResultChartType
        {
            get; private set;
        }
        public string ResultXColumn
        {
            get; private set;
        }
        public string ResultYColumn
        {
            get; private set;
        }
        public string ResultAggregation
        {
            get; private set;
        }

        public bool IsConfirmed { get; private set; } = false;
        public Action CloseAction
        {
            get; set;
        }

        // =========================================================
        // [Observable Properties] UI 바인딩용 상태값 (입력 필드)
        // =========================================================

        [ObservableProperty]
        private ObservableCollection<string> tableList;

        [ObservableProperty]
        private string selectedTable;

        [ObservableProperty]
        private ObservableCollection<string> chartTypes = new ObservableCollection<string>
        {
            "Line",
            "Bar",
            "Scatter",
            "Heatmap"
        };

        [ObservableProperty]
        private string selectedChartType = "Line";

        [ObservableProperty]
        private ObservableCollection<string> columnList;

        [ObservableProperty]
        private string selectedXColumn;

        [ObservableProperty]
        private string selectedYColumn;

        [ObservableProperty]
        private ObservableCollection<string> aggregationList = new ObservableCollection<string>
        {
            "None",
            "SUM",
            "AVG",
            "COUNT",
            "MIN",
            "MAX"
        };

        [ObservableProperty]
        private string selectedAggregation = "SUM";

        // =========================================================
        // [Constructor] 생성자
        // =========================================================
        public ChartConfigViewModel(DataService ds)
        {
            _dataService = ds;

            // 초기 데이터 로드
            TableList = new ObservableCollection<string>(_dataService.GetTableNames());
            ColumnList = new ObservableCollection<string>();

            // 첫 번째 테이블 자동 선택
            if (TableList.Count > 0)
            {
                SelectedTable = TableList[0];
            }
        }

        // =========================================================
        // [Event Hooks] 속성 변경 감지
        // =========================================================

        /// <summary>
        /// 테이블이 변경되면 해당 테이블의 컬럼 목록을 새로 불러옵니다.
        /// </summary>
        partial void OnSelectedTableChanged(string value)
        {
            if (string.IsNullOrEmpty(value))
                return;

            var cols = _dataService.GetColumns(value);
            ColumnList = new ObservableCollection<string>(cols);

            // X, Y축 기본값 자동 설정 (편의성)
            if (cols.Count > 0)
                SelectedXColumn = cols[0];

            if (cols.Count > 1)
                SelectedYColumn = cols[1];
            else if (cols.Count > 0)
                SelectedYColumn = cols[0];
        }

        // =========================================================
        // [Commands] 버튼 동작
        // =========================================================

        [RelayCommand]
        public void Confirm()
        {
            // 필수 값 유효성 검사
            if (string.IsNullOrEmpty(SelectedTable) ||
                string.IsNullOrEmpty(SelectedXColumn) ||
                string.IsNullOrEmpty(SelectedYColumn))
            {
                return;
            }

            // 결과 저장
            ResultTableName = SelectedTable;
            ResultChartType = SelectedChartType;
            ResultXColumn = SelectedXColumn;
            ResultYColumn = SelectedYColumn;
            ResultAggregation = SelectedAggregation;

            // 상태 변경 및 닫기
            IsConfirmed = true;
            CloseAction?.Invoke();
        }

        [RelayCommand]
        public void Cancel()
        {
            IsConfirmed = false;
            CloseAction?.Invoke();
        }
    }
}
