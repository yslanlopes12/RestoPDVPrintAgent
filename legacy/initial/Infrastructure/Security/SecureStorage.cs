using System.Security.Cryptography;
using Microsoft.Win32;

namespace Restopdv.PrintAgent.Infrastructure.Security;

/// <summary>
/// Armazenamento seguro de credenciais usando DPAPI (Windows Data Protection API)
/// </summary>
public class SecureStorage
{
    private const string RegistryKeyPath = @"Software\Restopdv\PrintAgent";
    private const string TokenValueName = "AuthToken";
    private const string RefreshTokenValueName = "RefreshToken";

    /// <summary>
    /// Armazena token de forma segura usando DPAPI
    /// </summary>
    public static void StoreToken(string token)
    {
        if (string.IsNullOrEmpty(token))
            return;

        try
        {
            var data = System.Text.Encoding.UTF8.GetBytes(token);
            var protectedData = ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
            var base64 = Convert.ToBase64String(protectedData);

            using var key = Registry.CurrentUser.CreateSubKey(RegistryKeyPath);
            key?.SetValue(TokenValueName, base64, RegistryValueKind.String);
        }
        catch
        {
            // Falha silenciosa - token não crítico
        }
    }

    /// <summary>
    /// Recupera token armazenado
    /// </summary>
    public static string? RetrieveToken()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RegistryKeyPath);
            var base64 = key?.GetValue(TokenValueName) as string;
            if (string.IsNullOrEmpty(base64))
                return null;

            var protectedData = Convert.FromBase64String(base64);
            var data = ProtectedData.Unprotect(protectedData, null, DataProtectionScope.CurrentUser);
            return System.Text.Encoding.UTF8.GetString(data);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Remove token armazenado
    /// </summary>
    public static void ClearToken()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RegistryKeyPath, true);
            key?.DeleteValue(TokenValueName, false);
        }
        catch { }
    }

    /// <summary>
    /// Armazena refresh token
    /// </summary>
    public static void StoreRefreshToken(string token)
    {
        if (string.IsNullOrEmpty(token))
            return;

        try
        {
            var data = System.Text.Encoding.UTF8.GetBytes(token);
            var protectedData = ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
            var base64 = Convert.ToBase64String(protectedData);

            using var key = Registry.CurrentUser.CreateSubKey(RegistryKeyPath);
            key?.SetValue(RefreshTokenValueName, base64, RegistryValueKind.String);
        }
        catch { }
    }

    /// <summary>
    /// Recupera refresh token
    /// </summary>
    public static string? RetrieveRefreshToken()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RegistryKeyPath);
            var base64 = key?.GetValue(RefreshTokenValueName) as string;
            if (string.IsNullOrEmpty(base64))
                return null;

            var protectedData = Convert.FromBase64String(base64);
            var data = ProtectedData.Unprotect(protectedData, null, DataProtectionScope.CurrentUser);
            return System.Text.Encoding.UTF8.GetString(data);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Remove refresh token
    /// </summary>
    public static void ClearRefreshToken()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RegistryKeyPath, true);
            key?.DeleteValue(RefreshTokenValueName, false);
        }
        catch { }
    }

    /// <summary>
    /// Limpa todas as credenciais
    /// </summary>
    public static void ClearAll()
    {
        ClearToken();
        ClearRefreshToken();
    }
}