using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
namespace SelfBI.Controls.Components
{
    public partial class AxisSelector : UserControl
    {
        public AxisSelector()
        {
            InitializeComponent();
        }
        public static readonly DependencyProperty AxisPartsProperty = DependencyProperty.Register("AxisParts", typeof(IEnumerable), typeof(AxisSelector)); public IEnumerable AxisParts
        {
            get
            {
                return (IEnumerable)GetValue(AxisPartsProperty);
            }
            set
            {
                SetValue(AxisPartsProperty, value);
            }
        }
        public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register("Columns", typeof(IEnumerable), typeof(AxisSelector)); public IEnumerable Columns
        {
            get
            {
                return (IEnumerable)GetValue(ColumnsProperty);
            }
            set
            {
                SetValue(ColumnsProperty, value);
            }
        }
        public static readonly DependencyProperty AddAxisPartCommandProperty = DependencyProperty.Register("AddAxisPartCommand", typeof(ICommand), typeof(AxisSelector)); public ICommand AddAxisPartCommand
        {
            get
            {
                return (ICommand)GetValue(AddAxisPartCommandProperty);
            }
            set
            {
                SetValue(AddAxisPartCommandProperty, value);
            }
        }
        public static readonly DependencyProperty RemoveAxisPartCommandProperty = DependencyProperty.Register("RemoveAxisPartCommand", typeof(ICommand), typeof(AxisSelector)); public ICommand RemoveAxisPartCommand
        {
            get
            {
                return (ICommand)GetValue(RemoveAxisPartCommandProperty);
            }
            set
            {
                SetValue(RemoveAxisPartCommandProperty, value);
            }
        }
        private void ClosePopup_Click(object sender, RoutedEventArgs e)
        {
            var parent = (DependencyObject)sender;
            while (parent != null && !(parent is Popup))
            {
                parent = VisualTreeHelper.GetParent(parent);
            }
            if (parent is Popup p)
            {
                p.IsOpen = false;
            }
        }
    }
}
