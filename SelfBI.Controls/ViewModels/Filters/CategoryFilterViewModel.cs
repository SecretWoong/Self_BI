using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using SelfBI.Core.Messages;
using System.Collections.ObjectModel;
namespace SelfBI.Controls.ViewModels.Filters
{
	public partial class CheckableItem : ObservableObject
	{
		[ObservableProperty] private string _value;
		[ObservableProperty] private bool _isChecked;
		private CategoryFilterViewModel _p;
		public CheckableItem(string v, bool c, CategoryFilterViewModel p)
		{
			_value = v;
			_isChecked = c;
			_p = p;
		}
		partial void OnIsCheckedChanged(bool v) => _p.NotifyChange();
	}
	public partial class CategoryFilterViewModel : FilterBaseViewModel
	{
		[ObservableProperty] private ObservableCollection<CheckableItem> _items;
		public CategoryFilterViewModel(string t, string c, System.Collections.Generic.List<string> vals) : base(t, c)
		{
			_items = new ObservableCollection<CheckableItem>();

			foreach (var v in vals)
			{
				_items.Add(new CheckableItem(v, true, this));
			}
		}
		public override bool IsActive => Items.Any(i => !i.IsChecked); 
		public System.Collections.Generic.List<string> GetSelectedValues() => Items.Where(i => i.IsChecked).Select(i => i.Value).ToList(); 
		public void NotifyChange() => WeakReferenceMessenger.Default.Send(new FilterChangedMessage(TableName, ColumnName));

	}
}
