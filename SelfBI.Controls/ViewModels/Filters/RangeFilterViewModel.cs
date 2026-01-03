using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;

using SelfBI.Core.Messages;
namespace SelfBI.Controls.ViewModels.Filters
{
	public abstract partial class FilterBaseViewModel : ViewModelBase
	{
		[ObservableProperty] 
		private string columnName;
		
		[ObservableProperty] 
		private string tableName;

		public FilterBaseViewModel(string t, string c)
		{
			tableName = t;
			columnName = c;
		}
		public abstract bool IsActive
		{
			get;
		}
	}
	public partial class RangeFilterViewModel : FilterBaseViewModel
	{
		[ObservableProperty]
        private double min;

		[ObservableProperty]
        private double max;

		[ObservableProperty][NotifyPropertyChangedFor(nameof(IsActive))]
        private double selectedMin;

		[ObservableProperty][NotifyPropertyChangedFor(nameof(IsActive))]
        private double selectedMax;
		public RangeFilterViewModel(string t, string c, double min, double max) : base(t, c)
		{
			this.min = min; 
			this.max = max; 
			this.selectedMin = min; 
			this.selectedMax = max;
		}
		public override bool IsActive => SelectedMin > Min || SelectedMax < Max;

		//  마우스 업 이벤트 시 호출 (지연된 실행)
		public void CommitFilter()
		{
			WeakReferenceMessenger.Default.Send(new FilterChangedMessage(TableName, ColumnName));
		}
	}
}
