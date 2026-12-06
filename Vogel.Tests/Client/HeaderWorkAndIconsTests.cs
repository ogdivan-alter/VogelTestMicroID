using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vogel.Client.Components;
using Vogel.Client.Services;
using Xunit;

namespace Vogel.Tests.Client;

public class HeaderWorkAndIconsTests
{
    private static string GetRepoRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

    [Fact]
    public void AllReferencedIconsInClientAndShared_ShouldExistPhysicallyAndBeSafeSvg()
    {
        var repoRoot = GetRepoRoot();
        var iconsDir = Path.Combine(repoRoot, "Vogel.Client", "wwwroot", "icons");
        Assert.True(Directory.Exists(iconsDir), $"Directorio de íconos no encontrado: {iconsDir}");

        var iconRegex = new Regex(@"icons/([a-zA-Z0-9_-]+\.svg)", RegexOptions.Compiled);
        var referencedIcons = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var project in new[] { "Vogel.Client", "Vogel.Shared" })
        {
            var projectDir = Path.Combine(repoRoot, project);
            foreach (var file in Directory.EnumerateFiles(projectDir, "*.*", SearchOption.AllDirectories))
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
                    file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var ext = Path.GetExtension(file);
                if (!ext.Equals(".razor", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".cs", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var content = File.ReadAllText(file);
                foreach (Match match in iconRegex.Matches(content))
                {
                    referencedIcons.Add(match.Groups[1].Value);
                }
            }
        }

        Assert.NotEmpty(referencedIcons);

        foreach (var iconFileName in referencedIcons)
        {
            var fullPath = Path.Combine(iconsDir, iconFileName);
            Assert.True(File.Exists(fullPath), $"Falta el archivo SVG referenciado en código: icons/{iconFileName}");
        }

        var forbiddenAttrRegex = new Regex(@"\b(on[a-z]+|href|xlink:href)\s*=", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        foreach (var svgPath in Directory.EnumerateFiles(iconsDir, "*.svg", SearchOption.TopDirectoryOnly))
        {
            var svgText = File.ReadAllText(svgPath);
            var doc = XDocument.Parse(svgText);
            Assert.Equal("svg", doc.Root?.Name.LocalName);
            Assert.DoesNotContain("<script", svgText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("foreignObject", svgText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("javascript:", svgText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("data:", svgText, StringComparison.OrdinalIgnoreCase);
            Assert.False(forbiddenAttrRegex.IsMatch(svgText), $"Atributo prohibido detectado en {Path.GetFileName(svgPath)}");
        }
    }

    [Theory]
    [InlineData("user", "icons/user.svg")]
    [InlineData("building", "icons/building.svg")]
    [InlineData("person-check", "icons/person-check.svg")]
    [InlineData("icons/edit.svg", "icons/edit.svg")]
    [InlineData("/icons/edit.svg", "icons/edit.svg")]
    [InlineData("../secret.svg", "")]
    [InlineData("%2e%2e/secret.svg", "")]
    [InlineData("//evil.example/a.svg", "")]
    [InlineData("\\\\evil.example\\a.svg", "")]
    [InlineData("/\\evil.example/a.svg", "")]
    [InlineData("javascript:alert(1)", "")]
    [InlineData("vbscript:msgbox(1)", "")]
    [InlineData("file:///etc/passwd", "")]
    [InlineData("https://evil.example/a.svg", "")]
    [InlineData("data:image/svg+xml,<svg/>", "")]
    [InlineData("/api/auth/logout", "")]
    [InlineData("icons/edit.svg?x=1", "")]
    [InlineData("   ", "")]
    public void IconPathHelper_ResolveIconSrc_ShouldNormalizeBareNamesAndRejectUnsafeValues(string input, string expected)
    {
        Assert.Equal(expected, IconPathHelper.ResolveIconSrc(input));
    }

    [Fact]
    public async Task HeaderWork_WithoutBannerContent_ShouldPreserveOriginalMarkup()
    {
        var html = await RenderHeaderWorkAsync(new Dictionary<string, object?>
        {
            [nameof(HeaderWork.Title)] = "Administración de Roles",
            [nameof(HeaderWork.TextExit)] = "Salir"
        });

        Assert.Contains("vogel-header-work", html);
        Assert.DoesNotContain("vogel-header-work--has-banner", html);
        Assert.DoesNotContain("vogel-header-work__banner", html);
    }

    [Fact]
    public async Task HeaderWork_WithBannerContent_ShouldRenderConfirmAndSuccessInsideHeader()
    {
        var html = await RenderHeaderWorkAsync(new Dictionary<string, object?>
        {
            [nameof(HeaderWork.Title)] = "Editar Rol",
            [nameof(HeaderWork.TextExit)] = "Salir",
            [nameof(HeaderWork.BannerContent)] = (RenderFragment)(b =>
            {
                b.OpenElement(0, "div");
                b.AddAttribute(1, "class", "vogel-header-banner vogel-header-banner--confirm");
                b.AddContent(2, "¿Desea salir del formulario?");
                b.CloseElement();
            })
        });

        Assert.Contains("vogel-header-work--has-banner", html);
        Assert.Contains("vogel-header-work__banner", html);
        Assert.Contains("¿Desea salir del formulario?", html);
    }

    [Theory]
    [InlineData("Vogel.Client/Pages/TreeWork/AdmTools/AdmSecurity/AdmPriv/AdmPrivForm.razor")]
    [InlineData("Vogel.Client/Pages/TreeWork/AdmTools/AdmSecurity/AdmRole/AdmRoleForm.razor")]
    [InlineData("Vogel.Client/Pages/TreeWork/AdmTools/AdmSecurity/AdmSystem/AdmSystemForm.razor")]
    [InlineData("Vogel.Client/Pages/TreeWork/AdmTools/AdmSecurity/AdmUser/AdmUserForm.razor")]
    [InlineData("Vogel.Client/Pages/Demo/FormMockView.razor")]
    public void Forms_ShouldRenderMessagesInsideHeaderWorkBannerContent(string relativePath)
    {
        var fullPath = Path.Combine(GetRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
        var content = File.ReadAllText(fullPath);

        Assert.Contains("<BannerContent>", content, StringComparison.Ordinal);
        Assert.Contains("vogel-header-banner--success", content, StringComparison.Ordinal);
        Assert.DoesNotContain("vogel-form-alert-success", content, StringComparison.Ordinal);
        Assert.DoesNotContain("vogel-form-alert-error", content, StringComparison.Ordinal);
    }

    private static async Task<string> RenderHeaderWorkAsync(Dictionary<string, object?> parameters)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<NavigationManager>(new FakeNavigationManager());

        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);
        var parameterView = ParameterView.FromDictionary(parameters);

        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<HeaderWork>(parameterView);
            return WebUtility.HtmlDecode(output.ToHtmlString());
        });
    }

    private sealed class FakeNavigationManager : NavigationManager
    {
        public FakeNavigationManager()
        {
            Initialize("http://localhost/", "http://localhost/test");
        }

        protected override void NavigateToCore(string uri, bool forceLoad)
        {
        }
    }
}
