using Apache.Arrow;
using Apache.Arrow.Types;
using DuckDB.NET.Data;
using SelfBI.Core.Models;
using System.Numerics;

namespace SelfBI.Core.Services
{
	/// <summary>
	/// DuckDB 연결 수명 주기 관리 및 데이터 처리 핵심 서비스입니다.
	/// <para>
	/// [동작 모드]
	/// - <b>Disk 모드</b>: 파일 기반 DB(SelfBI_Temp.db)를 사용합니다. 대용량 처리에 유리하며 작업마다 새로운 Connection을 맺어 격리성을 확보합니다.
	/// - <b>Memory 모드</b>: 인메모리 DB(:memory:)를 사용합니다. 속도가 빠르지만 단일 공유 Connection을 사용하므로 락(Lock)을 통한 동시성 제어가 필수입니다.
	/// </para>
	/// </summary>
	public sealed class DataService : IDisposable
	{
		private const string DbFile = "SelfBI_Temp.db";

		// 동시성 제어를 위한 락 (메모리 모드 및 쓰기 작업 보호)
		private readonly object _queryLock = new object();

		// Memory 모드에서 사용할 공유 연결 객체
		private DuckDBConnection? _sharedConnection;

		// 현재 모드에 따른 연결 문자열
		private string _connectionString = string.Empty;

		/// <summary>
		/// 현재 서비스가 Memory 모드(In-Memory)로 동작 중인지 여부입니다.
		/// </summary>
		public bool IsMemoryMode { get; private set; }

		public DataService()
		{
			// 기본값: Disk 모드로 시작
			ResetConnection(useMemory: false);
		}

		// =====================================================================
		// Connection / Mode Management
		// =====================================================================

		/// <summary>
		/// DB 운영 모드를 전환하고 연결을 재설정합니다.
		/// </summary>
		/// <param name="useMemory">
		/// true: Memory 모드 (공유 연결 사용)
		/// false: Disk 모드 (파일 DB 사용)
		/// </param>
		public void ResetConnection(bool useMemory)
		{
			lock (_queryLock)
			{
				// 기존 공유 연결 해제
				DisposeSharedConnection();

				IsMemoryMode = useMemory;
				_connectionString = useMemory ? "Data Source=:memory:" : $"Data Source={DbFile}";

				// Disk 모드로 전환 시, 이전 잔여 파일 정리
				if (!useMemory)
				{
					CleanUpDatabaseFiles();
				}

				// 공유 연결 초기화 (Memory 모드는 계속 쓰고, Disk 모드는 초기화 용도로만 잠시 사용)
				_sharedConnection = new DuckDBConnection(_connectionString);
				_sharedConnection.Open();

				// 개발 및 테스트를 위한 샘플 데이터 생성
				InitializeDummyData();
			}
		}

		/// <summary>
		/// 공유 연결 객체를 안전하게 해제합니다.
		/// </summary>
		private void DisposeSharedConnection()
		{
			if (_sharedConnection != null)
			{
				_sharedConnection.Dispose();
				_sharedConnection = null;
			}
		}

		/// <summary>
		/// 임시 데이터베이스 파일 및 WAL(Write-Ahead Log) 파일을 삭제합니다.
		/// </summary>
		private static void CleanUpDatabaseFiles()
		{
			try
			{
				if (File.Exists(DbFile))
				{
					File.Delete(DbFile);
				}

				if (File.Exists(DbFile + ".wal"))
				{
					File.Delete(DbFile + ".wal");
				}
			}
			catch
			{
				// 파일이 다른 프로세스에 의해 잠겨있거나 사용 중일 경우 무시합니다.
			}
		}

		/// <summary>
		/// 테스트용 더미 테이블(MyData, SalesData)을 생성합니다.
		/// </summary>
		private void InitializeDummyData()
		{
			if (_sharedConnection == null)
			{
				return;
			}

			using (DuckDBCommand cmd = _sharedConnection.CreateCommand())
			{
				// 1. 인사 데이터 (MyData)
				cmd.CommandText =
					"""
                    CREATE OR REPLACE TABLE MyData AS
                    SELECT
                        (random()*100)::INT as Age,
                        (3000+random()*7000)::INT as Salary,
                        (random()*10)::INT as Score,
                        CASE WHEN (random()>0.5) THEN 'IT' ELSE 'HR' END as Department
                    FROM range(0, 1000000);
                    """;
				cmd.ExecuteNonQuery();

				// 2. 판매 데이터 (SalesData)
				cmd.CommandText =
					"""
                    CREATE OR REPLACE TABLE SalesData AS
                    SELECT
                        (random()*50)::INT as RegionID,
                        CASE WHEN (random()>0.1) THEN (random()*10000)::INT ELSE NULL END as Amount,
                        (random()*100)::INT as Discount,
                        CASE WHEN (random()>0.5) THEN 'Online' ELSE 'Offline' END as Channel
                    FROM range(0, 1000000);
                    """;
				cmd.ExecuteNonQuery();
			}
		}

		// =====================================================================
		// Identifier / Literal Helpers
		// =====================================================================

		/// <summary>
		/// SQL 식별자(테이블명, 컬럼명)를 안전하게 이스케이프 처리합니다.
		/// (예: "Column Name" -> ""Column Name"")
		/// </summary>
		private static string QuoteIdentifier(string id)
		{
			if (string.IsNullOrWhiteSpace(id))
			{
				return id;
			}

			if (id.StartsWith("\"", StringComparison.Ordinal) && id.EndsWith("\"", StringComparison.Ordinal))
			{
				return id;
			}

			return $"\"{id.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
		}

		/// <summary>
		/// SQL 문자열 리터럴 내의 작은따옴표(')를 이스케이프 처리합니다.
		/// (예: O'Neil -> O''Neil)
		/// </summary>
		private static string EscapeSqlString(string val)
		{
			if (string.IsNullOrEmpty(val))
			{
				return string.Empty;
			}

			return val.Replace("'", "''", StringComparison.Ordinal);
		}

		// =====================================================================
		// Import Logic
		// =====================================================================

		/// <summary>
		/// 외부 파일(CSV, Parquet)을 로드하여 DuckDB 내에 테이블 또는 뷰를 생성합니다.
		/// </summary>
		/// <param name="path">파일의 전체 경로</param>
		/// <param name="useView">
		/// true: VIEW 생성 (데이터 복사 없이 파일 직접 참조, 빠름)
		/// false: TABLE 생성 (데이터를 DB로 가져옴, 쿼리 속도 유리)
		/// </param>
		/// <returns>생성된 테이블/뷰의 이름 (중복 시 자동 넘버링)</returns>
		public string? LoadFile(string path, bool useView)
		{
			if (string.IsNullOrWhiteSpace(path))
			{
				return null;
			}

			string baseName = Path.GetFileNameWithoutExtension(path);
			string finalName = baseName;

			// DuckDB는 윈도우 경로(\) 처리에 민감할 수 있어 슬래시(/)로 치환합니다.
			string safePath = path.Replace("'", "''", StringComparison.Ordinal).Replace("\\", "/", StringComparison.Ordinal);

			string ext = Path.GetExtension(path).ToLowerInvariant();

			// 확장자에 따른 읽기 함수 결정 (CSV Auto Detection vs Parquet)
			string readerFunc = ext == ".csv"
				? $"read_csv_auto('{safePath}')"
				: $"read_parquet('{safePath}')";

			lock (_queryLock)
			{
				EnsureSharedConnection();

				// 1) 테이블 이름 중복 방지 로직
				HashSet<string> existingTables = GetExistingTablesUnsafe();
				int counter = 1;

				while (existingTables.Contains(finalName))
				{
					finalName = $"{baseName}_{counter++}";
				}

				// 2) 객체 생성 실행
				string objType = useView ? "VIEW" : "TABLE";

				using (DuckDBCommand cmd = _sharedConnection!.CreateCommand())
				{
					cmd.CommandText = $"CREATE OR REPLACE {objType} {QuoteIdentifier(finalName)} AS SELECT * FROM {readerFunc};";
					cmd.ExecuteNonQuery();

					// Disk 모드일 경우:
					// 현재 연결에서 쓴 데이터를 파일에 기록(CHECKPOINT)하고,
					// 다른 연결에서도 즉시 조회 가능하도록 워밍업(WarmUp)을 수행합니다.
					if (!IsMemoryMode)
					{
						cmd.CommandText = "CHECKPOINT;";
						cmd.ExecuteNonQuery();
						WarmUpDiskVisibility(finalName);
					}
				}

				return finalName;
			}
		}

		/// <summary>
		/// 공유 연결이 닫혀있다면 다시 엽니다. (방어 코드)
		/// </summary>
		private void EnsureSharedConnection()
		{
			if (_sharedConnection == null)
			{
				_sharedConnection = new DuckDBConnection(_connectionString);
				_sharedConnection.Open();
			}
		}

		/// <summary>
		/// (내부용) 현재 존재하는 모든 테이블 목록을 가져옵니다.
		/// 호출 시 이미 lock이 걸려있어야 합니다.
		/// </summary>
		private HashSet<string> GetExistingTablesUnsafe()
		{
			HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

			using (DuckDBCommand cmd = _sharedConnection!.CreateCommand())
			{
				cmd.CommandText = "SHOW TABLES";

				using (var reader = cmd.ExecuteReader())
				{
					while (reader.Read())
					{
						if (!reader.IsDBNull(0))
						{
							string? name = reader.GetValue(0)?.ToString();
							if (!string.IsNullOrWhiteSpace(name))
							{
								set.Add(name);
							}
						}
					}
				}
			}

			return set;
		}

		/// <summary>
		/// Disk 모드에서 테이블 생성 직후, 별도의 Connection을 맺어 쿼리를 날려봄으로써
		/// WAL(Write Ahead Log)이 반영되어 다른 연결에서도 테이블이 보이도록 유도합니다.
		/// </summary>
		private void WarmUpDiskVisibility(string tableName)
		{
			try
			{
				using (DuckDBConnection conn = new DuckDBConnection(_connectionString))
				{
					conn.Open();
					using (DuckDBCommand cmd = conn.CreateCommand())
					{
						cmd.CommandText = $"SELECT 1 FROM {QuoteIdentifier(tableName)} LIMIT 1;";
						cmd.ExecuteScalar();
					}
				}
			}
			catch
			{
				// 워밍업 실패는 기능상 치명적이지 않으므로 무시합니다.
			}
		}

		// =====================================================================
		// Metadata Methods
		// =====================================================================

		/// <summary>
		/// 현재 데이터베이스의 모든 테이블 목록을 반환합니다.
		/// </summary>
		public List<string> GetTableNames()
		{
			return ExecuteStringList("SHOW TABLES");
		}

		/// <summary>
		/// 특정 테이블의 전체 행 개수를 반환합니다.
		/// </summary>
		public long GetRowCount(string tableName)
		{
			return ExecuteScalar<long>($"SELECT COUNT(*) FROM {QuoteIdentifier(tableName)}");
		}

		/// <summary>
		/// 특정 테이블의 컬럼 정보를 조회합니다.
		/// </summary>
		public List<string> GetColumns(string tableName)
		{
			return ExecuteStringList($"DESCRIBE {QuoteIdentifier(tableName)}");
		}

		/// <summary>
		/// 지정된 컬럼이 숫자형(INT, DOUBLE 등)인지 확인합니다.
		/// </summary>
		public bool IsNumericColumn(string tableName, string columnName)
		{
			string sql =
				$"SELECT data_type FROM information_schema.columns " +
				$"WHERE table_name='{EscapeSqlString(tableName)}' AND column_name='{EscapeSqlString(columnName)}'";

			string? type = ExecuteScalar<string>(sql)?.ToUpperInvariant();

			if (type == null)
			{
				return false;
			}

			// DuckDB의 숫자 타입 키워드 포함 여부 확인
			return type.Contains("INT", StringComparison.Ordinal)
				|| type.Contains("DOUBLE", StringComparison.Ordinal)
				|| type.Contains("DECIMAL", StringComparison.Ordinal)
				|| type.Contains("FLOAT", StringComparison.Ordinal)
				|| type.Contains("BIGINT", StringComparison.Ordinal);
		}

		/// <summary>
		/// 숫자 컬럼의 최소값(Min)과 최대값(Max)을 조회합니다.
		/// 데이터가 없으면 기본값 (0, 100)을 반환합니다.
		/// </summary>
		public (double min, double max) GetColumnRange(string tableName, string columnName)
		{
			string sql = $"SELECT MIN({QuoteIdentifier(columnName)}), MAX({QuoteIdentifier(columnName)}) FROM {QuoteIdentifier(tableName)}";

			if (IsMemoryMode)
			{
				lock (_queryLock)
				{
					EnsureSharedConnection();
					return ReadMinMax(_sharedConnection!, sql);
				}
			}

			using (DuckDBConnection conn = new DuckDBConnection(_connectionString))
			{
				conn.Open();
				return ReadMinMax(conn, sql);
			}
		}

		private (double min, double max) ReadMinMax(DuckDBConnection conn, string sql)
		{
			using (DuckDBCommand cmd = conn.CreateCommand())
			{
				cmd.CommandText = sql;

				using (var reader = cmd.ExecuteReader())
				{
					if (reader.Read() && !reader.IsDBNull(0))
					{
						return (SafeConvertToDouble(reader.GetValue(0)), SafeConvertToDouble(reader.GetValue(1)));
					}
				}
			}

			return (0, 100);
		}

		/// <summary>
		/// 컬럼의 고유값(Distinct)을 최대 50개까지 조회합니다. (필터 UI 등에서 사용)
		/// </summary>
		public List<string> GetDistinctValues(string tableName, string columnName)
		{
			return ExecuteStringList(
				$"SELECT DISTINCT {QuoteIdentifier(columnName)} FROM {QuoteIdentifier(tableName)} ORDER BY 1 ASC LIMIT 50");
		}

		// =====================================================================
		// Query Execution & Arrow Conversion
		// =====================================================================

		/// <summary>
		/// SQL 쿼리를 실행하고 결과를 Apache Arrow 데이터셋으로 변환하여 반환합니다.
		/// <para>SciChart 등의 고성능 차트 라이브러리에 데이터를 바인딩하기 위해 최적화된 포맷입니다.</para>
		/// </summary>
		public ArrowDataSet? ExecuteQuery(string query)
		{
			if (string.IsNullOrWhiteSpace(query))
			{
				return null;
			}

			// Memory 모드: 공유 연결 사용 + Lock 필요
			if (IsMemoryMode)
			{
				lock (_queryLock)
				{
					EnsureSharedConnection();
					return ExecuteQueryInternal(_sharedConnection!, query);
				}
			}

			// Disk 모드: 독립 연결 사용
			using (DuckDBConnection conn = new DuckDBConnection(_connectionString))
			{
				conn.Open();
				return ExecuteQueryInternal(conn, query);
			}
		}

		/// <summary>
		/// 실제 쿼리 실행 및 데이터 변환 로직 (내부)
		/// </summary>
		private ArrowDataSet? ExecuteQueryInternal(DuckDBConnection conn, string query)
		{
			// 컬럼별 숫자 데이터 저장소 (SciChart 바인딩용 FloatArray)
			Dictionary<string, FloatArray.Builder> numericBuilders = new Dictionary<string, FloatArray.Builder>();

			// 컬럼별 문자열 라벨 리스트 (범주형 축 라벨용)
			Dictionary<string, List<string>> stringLabels = new Dictionary<string, List<string>>();

			// 문자열 값 -> 숫자 인덱스 매핑 (범주형 데이터를 숫자로 변환하기 위함)
			Dictionary<string, Dictionary<string, double>> stringIndexMaps = new Dictionary<string, Dictionary<string, double>>();

			List<string> columnNames = new List<string>();
			List<Field> fields = new List<Field>();

			using (DuckDBCommand cmd = conn.CreateCommand())
			{
				cmd.CommandText = query;

				try
				{
					using (var reader = cmd.ExecuteReader())
					{
						// 1) 스키마 파싱 및 빌더 초기화
						for (int i = 0; i < reader.FieldCount; i++)
						{
							string name = reader.GetName(i);

							// 컬럼명 중복 시 _index 접미사 추가
							if (numericBuilders.ContainsKey(name))
							{
								name = $"{name}_{i}";
							}

							columnNames.Add(name);
							numericBuilders[name] = new FloatArray.Builder().Reserve(10_000);
							fields.Add(new Field(name, FloatType.Default, nullable: true));
						}

						// 2) 데이터 읽기 및 변환 (Row -> Columnar)
						while (reader.Read())
						{
							for (int i = 0; i < reader.FieldCount; i++)
							{
								string colName = columnNames[i];
								float value;

								if (reader.IsDBNull(i))
								{
									value = float.NaN;
								}
								else
								{
									object raw = reader.GetValue(i);

									// 숫자형은 그대로 변환, 문자형은 인덱스로 변환
									if (IsNumeric(raw))
									{
										value = SafeConvertToFloat(raw);
									}
									else
									{
										// Categorical Data Handling:
										// 문자열("IT", "HR" 등)을 고유한 숫자 인덱스(0, 1)로 변환하고 매핑 정보를 저장
										string str = raw.ToString() ?? string.Empty;

										if (!stringIndexMaps.TryGetValue(colName, out Dictionary<string, double>? map))
										{
											map = new Dictionary<string, double>(StringComparer.Ordinal);
											stringIndexMaps[colName] = map;
											stringLabels[colName] = new List<string>();
										}

										if (!map.TryGetValue(str, out double idx))
										{
											idx = map.Count;
											map[str] = idx;
											stringLabels[colName].Add(str);
										}

										value = (float)idx;
									}
								}

								numericBuilders[colName].Append(value);
							}
						}
					}
				}
				catch (Exception ex)
				{
					System.Diagnostics.Debug.WriteLine(ex);
					return null;
				}
			}

			// 3) ArrowDataSet 최종 생성
			Schema schema = new Schema(fields, metadata: null);
			Dictionary<string, float[]> numericColumns = new Dictionary<string, float[]>();
			int rowCount = 0;

			foreach (var kvp in numericBuilders)
			{
				FloatArray arr = kvp.Value.Build();
				numericColumns[kvp.Key] = arr.Values.ToArray();
				rowCount = arr.Length;
			}

			return new ArrowDataSet(schema, numericColumns, stringLabels, rowCount);
		}

		// =====================================================================
		// Shared Helpers (Scalar / List Execution)
		// =====================================================================

		/// <summary>
		/// 단일 값을 반환하는 쿼리를 실행합니다. (예: COUNT, MAX)
		/// </summary>
		private T ExecuteScalar<T>(string sql)
		{
			if (IsMemoryMode)
			{
				lock (_queryLock)
				{
					EnsureSharedConnection();
					return ExecuteScalarInternal<T>(_sharedConnection!, sql);
				}
			}

			using (DuckDBConnection conn = new DuckDBConnection(_connectionString))
			{
				conn.Open();
				return ExecuteScalarInternal<T>(conn, sql);
			}
		}

		private static T ExecuteScalarInternal<T>(DuckDBConnection conn, string sql)
		{
			using (DuckDBCommand cmd = conn.CreateCommand())
			{
				cmd.CommandText = sql;
				object? result = cmd.ExecuteScalar();

				if (result == null || result is DBNull)
				{
					return default!;
				}

				return (T)Convert.ChangeType(result, typeof(T));
			}
		}

		/// <summary>
		/// 문자열 리스트를 반환하는 쿼리를 실행합니다. (예: SHOW TABLES)
		/// </summary>
		private List<string> ExecuteStringList(string sql)
		{
			if (IsMemoryMode)
			{
				lock (_queryLock)
				{
					EnsureSharedConnection();
					return ExecuteStringListInternal(_sharedConnection!, sql);
				}
			}

			using (DuckDBConnection conn = new DuckDBConnection(_connectionString))
			{
				conn.Open();
				return ExecuteStringListInternal(conn, sql);
			}
		}

		private static List<string> ExecuteStringListInternal(DuckDBConnection conn, string sql)
		{
			List<string> list = new List<string>();

			using (DuckDBCommand cmd = conn.CreateCommand())
			{
				cmd.CommandText = sql;

				using (var reader = cmd.ExecuteReader())
				{
					while (reader.Read())
					{
						if (reader.IsDBNull(0))
						{
							list.Add("<NULL>");
						}
						else
						{
							object? val = reader.GetValue(0);
							list.Add(val?.ToString() ?? "<NULL>");
						}
					}
				}
			}

			return list;
		}

		// =====================================================================
		// Numeric Conversion Helpers
		// =====================================================================

		/// <summary>
		/// BigInteger 등의 큰 숫자를 안전하게 float으로 변환합니다.
		/// </summary>
		private static float SafeConvertToFloat(object v)
		{
			if (v is BigInteger bi)
			{
				return (float)bi;
			}

			return Convert.ToSingle(v);
		}

		/// <summary>
		/// BigInteger 등의 큰 숫자를 안전하게 double로 변환합니다.
		/// </summary>
		private static double SafeConvertToDouble(object v)
		{
			if (v is BigInteger bi)
			{
				return (double)bi;
			}

			return Convert.ToDouble(v);
		}

		/// <summary>
		/// 객체가 숫자형 타입인지 확인합니다.
		/// </summary>
		private static bool IsNumeric(object v)
		{
			return v is sbyte
				|| v is byte
				|| v is short
				|| v is ushort
				|| v is int
				|| v is uint
				|| v is long
				|| v is ulong
				|| v is float
				|| v is double
				|| v is decimal
				|| v is BigInteger;
		}

		// =====================================================================
		// IDisposable Implementation
		// =====================================================================

		public void Dispose()
		{
			lock (_queryLock)
			{
				DisposeSharedConnection();

				// Disk 모드일 경우, 사용했던 임시 파일들을 정리합니다.
				if (!IsMemoryMode)
				{
					CleanUpDatabaseFiles();
				}
			}
		}
	}
}