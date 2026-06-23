using GustavosCompanion.App.ViewModels;
using System.Windows.Controls;

namespace GustavosCompanion.App.Views;

public partial class SetupView : UserControl
{
    public SetupView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (DataContext is SetupViewModel vm)
                await vm.RunSetupCommand.ExecuteAsync(null);
        };
    }
}
