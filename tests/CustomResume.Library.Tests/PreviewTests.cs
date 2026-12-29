using CustomResume.Library.Application.Components;
using CustomResume.Library.Infrastructure;
using CustomResume.Library.Infrastructure.Drafts;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor.Services;

namespace CustomResume.Library.Tests;

public sealed class PreviewTests : IAsyncDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("preview-tests-").FullName;
    private readonly ServiceProvider _services;
    private readonly HtmlRenderer _renderer;
    private readonly ISiteDraft _draft;

    public PreviewTests()
    {
        _services = new ServiceCollection()
            .AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance)
            .AddSingleton(typeof(ILogger<>), typeof(Logger<>))
            .AddMudServices()
            .AddSiteDraft(_folder)
            .AddSingleton(new AppInfoRouter(AppInfoRouterType.Blazor))
            .BuildServiceProvider();
        _renderer = new HtmlRenderer(_services, _services.GetRequiredService<ILoggerFactory>());
        _draft = _services.GetRequiredService<ISiteDraft>();
    }

    public async ValueTask DisposeAsync()
    {
        await _renderer.DisposeAsync();
        await _services.DisposeAsync();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public Task The_main_page_follows_edits_and_undo() => _renderer.Dispatcher.InvokeAsync(async () =>
    {
        var page = await _renderer.RenderComponentAsync<LandingPage>();

        await _draft.UpdateAsync(data => data.WebsiteData.MainPage.Title = "Edited title");
        await WaitFor(() => page.ToHtmlString().Contains("Edited title"));

        await _draft.UndoAsync();
        await WaitFor(() => page.ToHtmlString().Contains("Edited title") is false);
    });

    [Fact]
    public Task A_card_page_follows_edits_and_removal() => _renderer.Dispatcher.InvokeAsync(async () =>
    {
        var page = await _renderer.RenderComponentAsync<DisplayAllCardsPage>(ParameterView.FromDictionary(
            new Dictionary<string, object> { [nameof(DisplayAllCardsPage.ClientRouteName)] = "experience" }));

        await _draft.UpdateAsync(data => data.WebsiteData.OtherPages[0].Cards[0].Title = "Edited card");
        await WaitFor(() => page.ToHtmlString().Contains("Edited card"));

        await _draft.UpdateAsync(data => data.WebsiteData.OtherPages.RemoveAt(0));
        await WaitFor(() => page.ToHtmlString().Contains("This page does not exist"));
    });

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 100 && condition() is false; i++) await Task.Delay(20);
        Assert.True(condition());
    }
}
