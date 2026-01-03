using CommunityToolkit.Mvvm.Messaging.Messages;
namespace SelfBI.Core.Messages
{
	public class FilterChangedMessage : ValueChangedMessage<string>
	{
		public string TableName
		{
			get;
		}
		public FilterChangedMessage(string tableName, string columnName) : base(columnName)
		{
			TableName = tableName;
		}
	}
}
