using System.Text;

namespace SelfBI.Core.Services
{
	/// <summary>
	/// 데이터 필터링을 위한 기본 추상 클래스입니다.
	/// 대상 테이블과 컬럼 정보를 포함합니다.
	/// </summary>
	public abstract class FilterCondition
	{
		/// <summary>
		/// 필터링할 컬럼의 이름입니다.
		/// </summary>
		public string ColumnName { get; set; }

		/// <summary>
		/// 해당 컬럼이 속한 테이블의 이름입니다.
		/// </summary>
		public string TableName { get; set; }
	}

	/// <summary>
	/// 숫자형 데이터의 범위(최소값 ~ 최대값)를 필터링하는 조건입니다.
	/// 슬라이더 컨트롤 등에서 사용됩니다.
	/// </summary>
	public class RangeFilterCondition : FilterCondition
	{
		/// <summary>
		/// 범위의 최소값입니다.
		/// </summary>
		public double Min { get; set; }

		/// <summary>
		/// 범위의 최대값입니다.
		/// </summary>
		public double Max { get; set; }
	}

	/// <summary>
	/// 범주형 데이터(문자열 등)의 특정 값들을 필터링하는 조건입니다.
	/// 체크박스 리스트나 멀티 셀렉트에서 사용됩니다.
	/// </summary>
	public class CategoryFilterCondition : FilterCondition
	{
		/// <summary>
		/// 사용자가 선택한 값들의 목록입니다.
		/// "&lt;NULL&gt;" 문자열이 포함된 경우 IS NULL 조건을 생성합니다.
		/// </summary>
		public List<string> SelectedValues { get; set; }
	}

    /// <summary>
    /// 쿼리 생성 시 컬럼과 적용할 집계/변환 함수 정보를 담는 클래스입니다.
    /// (X축에도 Aggregation을 적용하기 위해 추가됨)
    /// </summary>
    public class QueryColumn
    {
        public string Name
        {
            get; set;
        }
        public string Aggregation
        {
            get; set;
        }

        public QueryColumn(string name, string agg = "None")
        {
            Name = name;
            Aggregation = agg;
        }
    }

    /// <summary>
    /// UI에서 선택한 옵션(축, 필터, 집계)을 기반으로 실제 실행 가능한 DuckDB SQL 쿼리를 생성하는 빌더 클래스입니다.
    /// </summary>
    public class QueryBuilder
	{
		/// <summary>
		/// 쿼리 결과에서 Y축(또는 집계 값)의 일관된 별칭(Alias)입니다.
		/// </summary>
		public const string Y_ALIAS = "Y_Value";

		/// <summary>
		/// SQL 식별자(테이블명, 컬럼명)를 안전하게 감싸는 헬퍼 메서드입니다.
		/// 공백이나 특수문자가 포함된 경우를 대비해 큰따옴표(")로 감쌉니다.
		/// </summary>
		/// <param name="id">원본 식별자</param>
		/// <returns>이스케이프 처리된 식별자</returns>
		private string Q(string id)
		{
			if (string.IsNullOrWhiteSpace(id))
			{
				return id;
			}

			// 이미 따옴표로 감싸져 있다면 그대로 반환
			if (id.StartsWith("\"") && id.EndsWith("\""))
			{
				return id;
			}

			// 따옴표를 이스케이프("") 처리 후 감싸기
			return $"\"{id.Replace("\"", "\"\"")}\"";
		}

		/// <summary>
		/// 대량 데이터 조회 시 사용할 샘플링 전략을 정의합니다.
		/// </summary>
		public enum SamplingMode
		{
			/// <summary>
			/// DuckDB 전용 구문인 'USING SAMPLE n'을 사용합니다. (속도 빠름, 베르누이 샘플링 등)
			/// </summary>
			UsingSample,

			/// <summary>
			/// 표준 SQL 방식인 'ORDER BY ... LIMIT n'을 사용합니다. (결과가 결정적임)
			/// </summary>
			Limit
		}

		/// <summary>
		/// 현재 설정된 샘플링 전략입니다. (기본값: UsingSample)
		/// </summary>
		public SamplingMode SamplingStrategy { get; set; } = SamplingMode.UsingSample;

		/// <summary>
		/// 샘플링 또는 리미트 적용 시 가져올 최대 행 수입니다. (기본값: 200,000)
		/// </summary>
		public int SampleSize { get; set; } = 0;

        /// <summary>
        /// 컬럼명에 집계 함수를 적용한 SQL 표현식을 반환합니다.
        /// 예: SUM("Salary"), YEAR("Date"), "Region"
        /// </summary>
        private string ApplyAgg(string col, string agg)
        {
            string qCol = Q(col);
            if (string.IsNullOrWhiteSpace(agg) || agg.ToUpper() == "NONE")
            {
                return qCol;
            }
            

            // DuckDB/SQL 호환 함수 적용
            return $"{agg}({qCol})";
        }

        /// <summary>
        /// 일반적인 조회(Scatter, Line, Bar 등)를 위한 SQL 쿼리를 생성합니다.
        /// X축에도 집계 함수를 적용할 수 있도록 업그레이드되었습니다.
        /// </summary>
        /// <param name="tableName">대상 테이블명</param>
        /// <param name="xColumns">X축 컬럼 정보 리스트 (이름+집계함수)</param>
        /// <param name="yColumn">Y축 컬럼명 (집계 대상)</param>
        /// <param name="filters">적용할 필터 목록</param>
        /// <param name="aggregationFunction">Y축 집계 함수 (SUM, AVG 등)</param>
        /// <returns>완성된 SELECT SQL 문자열</returns>
        public string BuildQuery(
            string tableName,
            List<QueryColumn> xColumns, // ★ [변경] string -> QueryColumn 리스트
            string yColumn,
            List<FilterCondition> filters,
            string aggregationFunction = null)
        {
            // Y축 집계 모드 확인
            bool isYAgg = !string.IsNullOrWhiteSpace(aggregationFunction) && aggregationFunction.ToUpper() != "NONE";

            var sb = new StringBuilder();

            // 1. SELECT 절 구성
            sb.Append("SELECT ");

            // ★ [수정] X축 컬럼들 (함수 적용)
            List<string> selectX = new List<string>();
            List<string> groupX = new List<string>();

            if (xColumns != null && xColumns.Count > 0)
            {
                foreach (var col in xColumns)
                {
                    // 예: YEAR("Date") 또는 "Region"
                    string expr = ApplyAgg(col.Name, col.Aggregation);
                    selectX.Add(expr);
                    groupX.Add(expr); // 그룹핑에도 동일한 표현식 사용

                    sb.Append($"{expr}, ");
                }
            }

            // Y축 추가
            if (isYAgg)
            {
                if (aggregationFunction.ToUpper() == "COUNT")
                {
                    sb.Append($"COUNT(*) AS {Q(Y_ALIAS)}");
                }
                else
                {
                    sb.Append($"{aggregationFunction}({Q(yColumn)}) AS {Q(Y_ALIAS)}");
                }
            }
            else
            {
                sb.Append($"{Q(yColumn)} AS {Q(Y_ALIAS)}");
            }

            // FROM 절
            sb.Append($" FROM {Q(tableName)}");

            // 2. WHERE 절 구성
            var conditions = GetFilterConditions(tableName, filters);
            if (conditions.Count > 0)
            {
                sb.Append(" WHERE ");
                sb.Append(string.Join(" AND ", conditions));
            }

            // 3. GROUP BY / ORDER BY 구성
            // Spotfire처럼 X축에 변환(함수)이 들어가면 그 변환된 값을 기준으로 그룹핑해야 함
            string groupClause = string.Join(", ", groupX);

            if (isYAgg)
            {
                // 집계 쿼리: X축 표현식 기준으로 그룹핑
                if (!string.IsNullOrEmpty(groupClause))
                {
                    sb.Append($" GROUP BY {groupClause}");
                    sb.Append($" ORDER BY {groupClause} ASC");
                }
            }
            else
            {
                // 비집계(Raw Data): X축 기준 정렬
                if (!string.IsNullOrEmpty(groupClause))
                {
                    sb.Append($" ORDER BY {groupClause} ASC");

                    // SamplingStrategy에 따른 처리 (필요 시 주석 해제)
                    // if (SamplingStrategy == SamplingMode.Limit) sb.Append($" LIMIT {SampleSize}");
                }
            }

            return sb.ToString();
        }
      

        /// <summary>
        /// 히트맵(Heatmap) 시각화를 위한 밀도(Density) 계산 쿼리를 생성합니다.
        /// 데이터 영역을 격자(Grid)로 나누고 각 격자에 포함된 데이터 개수를 셉니다.
        /// </summary>
        /// <param name="tableName">테이블명</param>
        /// <param name="xColumn">X축 컬럼</param>
        /// <param name="yColumn">Y축 컬럼</param>
        /// <param name="xMin">X축 최소값 (Binning 시작점)</param>
        /// <param name="xMax">X축 최대값</param>
        /// <param name="yMin">Y축 최소값 (Binning 시작점)</param>
        /// <param name="yMax">Y축 최대값</param>
        /// <param name="resolution">격자 해상도 (예: 100이면 100x100 격자)</param>
        /// <param name="filters">필터 목록</param>
        /// <returns>XIdx, YIdx, Density를 반환하는 집계 쿼리</returns>
        public string BuildHeatmapQuery(
			string tableName,
			string xColumn,
			string yColumn,
			double xMin,
			double xMax,
			double yMin,
			double yMax,
			int resolution,
			List<FilterCondition> filters)
		{
			// 격자 하나의 크기(Step) 계산
			double xStep = (xMax - xMin) / resolution;
			double yStep = (yMax - yMin) / resolution;

			// 0으로 나누기 방지
			if (xStep == 0)
			{
				xStep = 1;
			}
			if (yStep == 0)
			{
				yStep = 1;
			}

			var sb = new StringBuilder();

			// Binning 수식: floor((값 - 최소값) / 간격) -> 정수 인덱스
			string xBin = $"CAST(FLOOR(({Q(xColumn)} - {xMin}) / {xStep}) AS INT)";
			string yBin = $"CAST(FLOOR(({Q(yColumn)} - {yMin}) / {yStep}) AS INT)";

			sb.Append($"SELECT {xBin} as XIdx, {yBin} as YIdx, COUNT(*) as Density FROM {Q(tableName)}");

			// 필터 조건 가져오기
			var conditions = GetFilterConditions(tableName, filters);

			// 히트맵은 시각화 범위 밖의 데이터는 계산할 필요가 없으므로 범위 조건 강제 추가
			conditions.Add($"{Q(xColumn)} BETWEEN {xMin} AND {xMax}");
			conditions.Add($"{Q(yColumn)} BETWEEN {yMin} AND {yMax}");

			if (conditions.Count > 0)
			{
				sb.Append(" WHERE ");
				sb.Append(string.Join(" AND ", conditions));
			}

			// 인덱스 기준으로 그룹핑하여 밀도 계산
			sb.Append(" GROUP BY XIdx, YIdx");
			return sb.ToString();
		}

		/// <summary>
		/// 필터 객체 리스트를 SQL WHERE 절의 조건 문자열 리스트로 변환합니다.
		/// </summary>
		/// <param name="tableName">현재 쿼리 대상 테이블</param>
		/// <param name="filters">필터 리스트</param>
		/// <returns>AND로 연결 가능한 조건 문자열 리스트</returns>
		private List<string> GetFilterConditions(string tableName, List<FilterCondition> filters)
		{
			var conditions = new List<string>();

			// 현재 테이블에 해당하는 필터만 선별
			var relevantFilters = filters?.Where(f => f.TableName == tableName).ToList();
			if (relevantFilters == null)
			{
				return conditions;
			}

			foreach (var filter in relevantFilters)
			{
				// 1. 범위 필터 (Range)
				if (filter is RangeFilterCondition range)
				{
					// NULL 값은 BETWEEN 연산에서 자동으로 제외됨
					conditions.Add($"{Q(range.ColumnName)} BETWEEN {range.Min} AND {range.Max}");
				}
				// 2. 범주형 필터 (Category)
				else if (filter is CategoryFilterCondition cat)
				{
					// 선택된 값이 없으면 결과가 없어야 함 (1=0)
					if (cat.SelectedValues == null || cat.SelectedValues.Count == 0)
					{
						conditions.Add("1=0");
						continue;
					}

					// UI에서 NULL을 표현하는 토큰("<NULL>")이 있는지 확인
					bool includeNull = cat.SelectedValues.Any(v => v == "<NULL>");

					// 실제 값들만 추출 및 SQL 이스케이프 처리
					var nonNullValues = cat.SelectedValues
						.Where(v => v != "<NULL>")
						.Select(v => $"'{EscapeSqlString(v)}'")
						.ToList();

					// "<NULL>"만 선택 해제하고 나머지 값도 없다면 결과 없음
					if (!includeNull && nonNullValues.Count == 0)
					{
						conditions.Add("1=0");
						continue;
					}

					// 조건절 생성
					if (includeNull && nonNullValues.Count > 0)
					{
						// 값도 있고 NULL도 포함된 경우: (Col IN (...) OR Col IS NULL)
						conditions.Add($"({Q(cat.ColumnName)} IN ({string.Join(", ", nonNullValues)}) OR {Q(cat.ColumnName)} IS NULL)");
					}
					else if (includeNull)
					{
						// NULL만 선택된 경우
						conditions.Add($"{Q(cat.ColumnName)} IS NULL");
					}
					else
					{
						// 일반 값들만 선택된 경우
						conditions.Add($"{Q(cat.ColumnName)} IN ({string.Join(", ", nonNullValues)})");
					}
				}
			}

			return conditions;
		}

		/// <summary>
		/// SQL 문자열 리터럴 내의 작은따옴표(')를 이스케이프('') 처리합니다.
		/// </summary>
		private string EscapeSqlString(string v)
		{
			if (v == null)
			{
				return "";
			}

			return v.Replace("'", "''");
		}
	}
}
