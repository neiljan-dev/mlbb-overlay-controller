using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.DependencyInjection;

namespace MlbbOverlay.Services;

public partial class Navigator : ObservableObject
{
    private readonly IServiceProvider _provider;

    [ObservableProperty]
    private ObservableObject? _currentViewModel;

    public Navigator(IServiceProvider provider)
    {
        _provider = provider;
    }
    public T Navigate<T>() where T : ObservableObject
    {
        var screen = _provider.GetRequiredService<T>();
        CurrentViewModel = screen;
        return screen;
    }

    public void NavigateTo(ObservableObject viewModel)
        => CurrentViewModel = viewModel;
}