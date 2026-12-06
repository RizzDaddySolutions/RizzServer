using Avalonia.Controls;
using RizzServer.App.ViewModels;

namespace RizzServer.App.Views;

public partial class OpcUaBrowserWindow : Window
{
    public OpcUaBrowserWindow()
    {
        InitializeComponent();
        WindowPlacementService.Attach(this, "OpcUaBrowser", restorePosition: false);
    }

    public OpcUaBrowserWindow(OpcUaBrowserViewModel vm) : this()
    {
        DataContext = vm;
        vm.Close = Close;
        Opened += async (_, _) => await vm.StartAsync();
    }

    /// <summary>Shows the browser modally; returns the number of tags added.</summary>
    public static async Task<int> RunAsync(Window owner, OpcUaBrowserViewModel vm)
    {
        await new OpcUaBrowserWindow(vm).ShowDialog(owner);
        return vm.Added;
    }
}

public partial class OpcUaCertificatesWindow : Window
{
    public OpcUaCertificatesWindow()
    {
        InitializeComponent();
        WindowPlacementService.Attach(this, "OpcUaCertificates", restorePosition: false);
        var vm = new OpcUaCertificatesViewModel();
        DataContext = vm;
        Opened += async (_, _) => await vm.RefreshAsync();
    }
}
