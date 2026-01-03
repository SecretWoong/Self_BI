using Apache.Arrow;

namespace SelfBI.Core.Models
{
	/// <summary>
	/// DuckDB 쿼리 결과를 차트 시각화에 최적화된 컬럼 기반(Columnar) 형태로 저장하는 데이터셋입니다.
	/// <para>
	/// SciChart와 같은 고성능 차트 라이브러리는 데이터를 Row-based(List of Objects)가 아닌 
	/// Column-based(Array of Structs) 형태로 처리할 때 성능이 극대화됩니다.
	/// </para>
	/// </summary>
	public sealed class ArrowDataSet
	{
		/// <summary>
		/// 데이터셋의 스키마 정보(컬럼명, 데이터 타입 등)를 정의합니다.
		/// Apache Arrow 표준 스키마를 따릅니다.
		/// </summary>
		public Schema Schema { get; }

		/// <summary>
		/// 실제 차트에 렌더링될 숫자 데이터들의 컬럼별 모음입니다.
		/// <para>
		/// Key: 컬럼명
		/// Value: float 배열 (성능을 위해 double 대신 float 사용)
		/// </para>
		/// <para>
		/// ※ 주의: 문자열 데이터(예: "IT", "HR")도 이 곳에는 숫자 인덱스(0.0, 1.0...)로 변환되어 저장됩니다.
		/// 실제 문자열 값은 <see cref="StringLabels"/>를 참조하여 매핑합니다.
		/// </para>
		/// </summary>
		public IReadOnlyDictionary<string, float[]> NumericColumns { get; }

		/// <summary>
		/// 범주형(Category) 축을 표현하기 위한 문자열 라벨 매핑 정보입니다.
		/// <para>
		/// Key: 컬럼명
		/// Value: 해당 컬럼의 고유 문자열 리스트 (인덱스가 곧 NumericColumns의 값과 대응됨)
		/// </para>
		/// </summary>
		public IReadOnlyDictionary<string, List<string>> StringLabels { get; }

		/// <summary>
		/// 전체 데이터의 행(Row) 개수입니다.
		/// 모든 컬럼 배열의 길이는 이 값과 동일해야 합니다.
		/// </summary>
		public int RowCount { get; }

		/// <summary>
		/// ArrowDataSet의 새 인스턴스를 초기화합니다.
		/// </summary>
		/// <param name="schema">Arrow 스키마</param>
		/// <param name="numericColumns">컬럼별 숫자 데이터 맵</param>
		/// <param name="stringLabels">범주형 데이터 라벨 맵</param>
		/// <param name="rowCount">총 행 개수</param>
		public ArrowDataSet(
			Schema schema,
			IReadOnlyDictionary<string, float[]> numericColumns,
			IReadOnlyDictionary<string, List<string>> stringLabels,
			int rowCount)
		{
			Schema = schema;
			NumericColumns = numericColumns;
			StringLabels = stringLabels;
			RowCount = rowCount;
		}
	}
}