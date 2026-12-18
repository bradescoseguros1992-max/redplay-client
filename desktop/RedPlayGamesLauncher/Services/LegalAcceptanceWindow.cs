using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace RedPlayGamesLauncher.Services;

internal sealed class LegalAcceptanceWindow : Window
{
    private const string PrivacyUrl = "https://brasilplayred.com.br/privacidade";
    private const string TermsUrl = "https://brasilplayred.com.br/termos";
    private readonly TextBlock _linkStatus = new()
    {
        TextWrapping = TextWrapping.Wrap,
        FontSize = 11,
        Foreground = Brush("#C7C1C5")
    };

    public LegalAcceptanceWindow()
    {
        Title = "Brasil Play Red — Boas-vindas";
        Width = 540;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brush("#171317");

        var body = new StackPanel { Margin = new Thickness(24), Spacing = 16 };
        body.Children.Add(new TextBlock
        {
            Text = "Bem-vindo ao Brasil Play Red",
            FontSize = 22,
            FontWeight = FontWeight.Bold,
            Foreground = Brushes.White
        });
        body.Children.Add(new TextBlock
        {
            Text = "Antes de continuar, leia os documentos oficiais. Eles explicam as condições de uso do serviço e como a privacidade é tratada.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
            Foreground = Brush("#E2E4E9")
        });

        var links = new StackPanel { Spacing = 7 };
        links.Children.Add(CreateDocumentLink("Política de Privacidade", PrivacyUrl));
        links.Children.Add(CreateDocumentLink("Termos de Uso", TermsUrl));
        body.Children.Add(links);
        body.Children.Add(_linkStatus);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 10
        };
        var decline = new Button { Content = "Recusar e Sair" };
        decline.Click += (_, _) => Close(false);
        var accept = new Button
        {
            Content = "Aceitar e Continuar",
            Background = Brush("#E5252A"),
            BorderBrush = Brush("#FF5A5F"),
            FontWeight = FontWeight.Bold
        };
        accept.Click += (_, _) => Close(true);
        actions.Children.Add(decline);
        actions.Children.Add(accept);
        body.Children.Add(actions);

        Content = body;
    }

    private Button CreateDocumentLink(string label, string url)
    {
        var link = new Button
        {
            Content = label,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = Brush("#FF6C72"),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        link.Click += (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                _linkStatus.Text = "Documento aberto no navegador.";
            }
            catch (Exception exception)
            {
                _linkStatus.Text = $"Não foi possível abrir o navegador. Acesse {url} ({exception.Message})";
            }
        };
        return link;
    }

    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
}
