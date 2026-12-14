using System;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace PkgSender.Views;

public partial class GuideWindow : Window
{
    public GuideWindow()
    {
        AvaloniaXamlLoader.Load(this);
        this.FindControl<Button>("CloseButton").Click += (_, _) => Close();
        if (!OperatingSystem.IsWindows())
        {
            this.FindControl<TextBlock>("DirectPcStep").Text =
                "1) PC — ajustes de red del escritorio (NetworkManager: IPv4 → Manual): " +
                "192.168.10.1 / máscara 255.255.255.0, puerta de enlace y DNS vacíos.";
            this.FindControl<TextBlock>("FirewallTip").Text =
                "• El envío llega pero la descarga no arranca — permite el TCP entrante en el puerto 9898 " +
                "(p. ej. sudo ufw allow 9898/tcp, o firewalld: sudo firewall-cmd --permanent --add-port=9898/tcp).";
        }
    }
}
