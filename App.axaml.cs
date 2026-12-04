using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using System;
using System.Net.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;
using RiesgoFiscalApp.Services;
using RiesgoFiscalApp.ViewModels;

namespace RiesgoFiscalApp;

public partial class App : Application
{
    private readonly HttpClient _httpClient = new() { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
    private readonly HttpClient _creditRiskHttpClient = new() { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var configuration = new ConfigurationBuilder()
                .SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile("appsettings.json", optional: true, reloadOnChange: true)
                .Build();
            var viewModel = new MainViewModel(new PdfTextExtractionService(),
                new DocumentExtractionService(_httpClient, configuration),
                new PythonCreditRiskService(_creditRiskHttpClient, configuration),
                new RiskLevelService(configuration), new DocumentValidationService(configuration),
                new RiskInterpretationService(_httpClient, configuration));
            desktop.MainWindow = new MainWindow { DataContext = viewModel };
            var reload = ChangeToken.OnChange(configuration.GetReloadToken,
                () => Dispatcher.UIThread.Post(viewModel.OnInterpretationConfigurationChanged));
            // Actualiza vigencia al cambiar el día y detecta PDFs locales eliminados durante la sesión.
            var validationTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            validationTimer.Tick += (_, _) => viewModel.ValidateDocumentation();
            validationTimer.Start();
            desktop.Exit += (_, _) =>
            {
                validationTimer.Stop(); reload.Dispose(); (configuration as IDisposable)?.Dispose();
                viewModel.CancelInterpretation();
                _httpClient.Dispose(); _creditRiskHttpClient.Dispose();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
