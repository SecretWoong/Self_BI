namespace SelfBI.App.ViewModels
{
	public class LogEntry
	{
		public int No
		{
			get; set;
		}
		public string Strategy
		{
			get; set;
		}
		public string BatchId
		{
			get; set;
		}
		public string Chart
		{
			get; set;
		}
		public string Source
		{
			get; set;
		}
		public string Action
		{
			get; set;
		}
		public string Duration
		{
			get; set;
		}

		// ★ [변경] 명칭 변경 (Query / Process / Assign)
		public string QueryTime
		{
			get; set;
		}
		public string ProcessTime // 기존 Convert/Bind 통합 (데이터 가공)
		{
			get; set;
		}
		public string AssignTime // 기존 Render/Bind (차트 할당)
		{
			get; set;
		}

		public string MemoryUsage
		{
			get; set;
		}
		public string Details
		{
			get; set;
		}
		public string LogColor { get; set; } = "#D4D4D4";
		public string FontWeight { get; set; } = "Normal";
	}
}