using System.Globalization;
using System.Reflection;
using DigiByte.Wallet.Services;
using DigiByte.Wallet.Services.DigiDollarMint;
using DigiByte.Web.Services;
using Microsoft.AspNetCore.Components;
using Xunit;

namespace DigiByte.Wallet.Tests.DigiDollarGuide;

/// <summary>
/// Spec 040 T007 (FR-008, research R5): the guide can never transact or reach the node. None of its components may take a
/// service that signs, sends, reads the wallet's contents or talks to the network, and none may render the real slide-to-confirm.
/// </summary>
public class GuideIsolationTests
{
    private static readonly Type[] Forbidden =
    [
        typeof(IDigiDollarMintService), typeof(IDigiDollarNodeApi), typeof(IDigiDollarService), typeof(IDdFeeSource),
        typeof(IDdSessionProvider), typeof(DigiDollarMintViewModel), typeof(WalletService), typeof(DigiDollarMintSwitch),
        typeof(DdOracleFeed), typeof(HttpClient),
    ];

    private static readonly Assembly Web = typeof(DigiByte.Web.Pages.DigiDollarGuide).Assembly;

    private static IEnumerable<Type> GuideTypes() =>
        Web.GetTypes()
            .Where(t => t.Namespace == "DigiByte.Web.Components.DigiDollar.Guide" || t == typeof(DigiByte.Web.Pages.DigiDollarGuide));

    [Fact]
    public void TheGuideHasComponents() =>
        Assert.Contains(GuideTypes(), t => t.Name == "DdGuidePlayer");

    [Fact]
    public void NoGuideComponent_InjectsAForbiddenService()
    {
        var bad = (
            from t in GuideTypes()
            from p in t.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            where p.GetCustomAttribute<InjectAttribute>() is not null
            where Forbidden.Any(f => f.IsAssignableFrom(p.PropertyType) || p.PropertyType.IsAssignableFrom(f))
            select $"{t.Name}.{p.Name}: {p.PropertyType.Name}").ToList();
        Assert.True(bad.Count == 0, "Guide components inject forbidden services: " + string.Join(", ", bad));
    }

    [Fact]
    public void NoGuideComponent_TakesAForbiddenServiceAsAParameter()
    {
        var bad = (
            from t in GuideTypes()
            from p in t.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            where p.GetCustomAttribute<ParameterAttribute>() is not null || p.GetCustomAttribute<CascadingParameterAttribute>() is not null
            where Forbidden.Any(f => f.IsAssignableFrom(p.PropertyType))
            select $"{t.Name}.{p.Name}").ToList();
        Assert.True(bad.Count == 0, "Guide components accept forbidden services: " + string.Join(", ", bad));
    }

    [Fact]
    public void DemoMintDisplay_TakesOnlyASampleAndACulture()
    {
        var allowed = new[] { typeof(MintWorkedExample), typeof(CultureInfo) };
        foreach (var ctor in typeof(DemoMintDisplay).GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            Assert.All(ctor.GetParameters(), p => Assert.Contains(p.ParameterType, allowed));
        Assert.True(new DemoMintDisplay(DigiDollarGuideMath.Mint(10_000, 4, 150, DigiDollarGuideMath.SamplePriceMicroUsd),
            CultureInfo.InvariantCulture).IsDemo);
    }

    [Fact]
    public void NoGuideFile_RendersTheRealSlideToConfirm()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "src", "src.sln"))) dir = dir.Parent;
        var web = Path.Combine(dir!.FullName, "src", "DigiByte.Web");
        var files = Directory.GetFiles(Path.Combine(web, "Components", "DigiDollar", "Guide"), "*.razor")
            .Append(Path.Combine(web, "Pages", "DigiDollarGuide.razor"));
        foreach (var f in files)
            Assert.DoesNotContain("<SlideToConfirm", File.ReadAllText(f));
    }
}
