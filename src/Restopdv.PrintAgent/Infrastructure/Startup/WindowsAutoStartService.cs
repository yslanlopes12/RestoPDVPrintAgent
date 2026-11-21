using Microsoft.Win32;
using Restopdv.PrintAgent.Core.Interfaces;

namespace Restopdv.PrintAgent.Infrastructure.Startup;

/// <summary>
/// Serviço de inicialização automática via chave Run do usuário atual
/// </summary>
public class WindowsAutoStartService : IAutoStartService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "RestopdvPrintAgent";
    private readonly string _exePath;

    public WindowsAutoStartService(string? exePath = null)
    {
        _exePath = exePath ?? Environment.ProcessPath ?? Application.ExecutablePath;
    }

    public bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
            var value = key?.GetValue(ValueName) as string;
            return !string.IsNullOrEmpty(value) && value.Contains(_exePath, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public bool IsRegistered()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
            return key?.GetValue(ValueName) != null;
        }
        catch
        {
            return false;
        }
    }

    public void SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
            if (key == null) throw new InvalidOperationException("Não foi possível acessar a chave de inicialização do Windows");

            if (enabled)
            {
                // Formato correto para caminhos com espaços
                var quotedPath = _exePath.Contains(' ') ? $"\"{_exePath}\"" : _exePath;
                key.SetValue(ValueName, quotedPath, RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, false);
            }
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Falha ao configurar inicialização automática: {ex.Message}", ex);
        }
    }

    public string RegisteredPath
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
                return key?.GetValue(ValueName) as string ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }
    }
}