using System.Runtime.InteropServices;
using System.Text;

namespace RizzServer.App;

/// <summary>
/// Remembers the API key of each headless service in the operating system's own secure store, so it is typed once:
/// Windows Credential Manager (DPAPI, per user), the macOS login Keychain, or the Secret Service on Linux
/// (GNOME Keyring, KWallet) through libsecret. Keys never go to <c>ui-settings.json</c> or any other file of ours.
/// When no secure store is available (a Linux desktop without a keyring) nothing is saved and
/// <see cref="IsAvailable"/> is false, so the key is asked for each time instead of being kept in plain text.
/// </summary>
public static class ApiKeyStore
{
    private const string Service = "RizzServer";

    private static readonly ISecretBackend? Backend = Create();

    /// <summary>For tests: replaces the OS store.</summary>
    internal static ISecretBackend? Override { get; set; }

    private static ISecretBackend? Current => Override ?? Backend;

    private static ISecretBackend? Create()
    {
        try
        {
            if (OperatingSystem.IsWindows()) return new WindowsCredentialManager();
            if (OperatingSystem.IsMacOS()) return new MacKeychain();
            if (OperatingSystem.IsLinux()) return LibSecret.TryCreate();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or TypeLoadException) { }
        return null;
    }

    public static bool IsAvailable => Current is not null;

    /// <summary>Where keys are kept, for the UI ("Windows Credential Manager", ...).</summary>
    public static string StoreName => Current?.Name ?? "no secure store";

    /// <summary>The account a key is saved under: the service address, lower case, without a trailing slash.</summary>
    public static string AccountFor(Uri url) => url.GetLeftPart(UriPartial.Path).TrimEnd('/').ToLowerInvariant();

    public static string? Get(Uri url)
    {
        try { return Current?.Get(Service, AccountFor(url)) is { Length: > 0 } key ? key : null; }
        catch (Exception ex) when (ex is SecretStoreException or DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    /// <summary>Saves (or replaces) the key for this address. Returns an error message, or null when it was saved.</summary>
    public static string? Save(Uri url, string apiKey)
    {
        if (Current is not { } store) return "No secure credential store is available on this computer, so the key was not saved.";
        try
        {
            store.Set(Service, AccountFor(url), apiKey);
            return null;
        }
        catch (Exception ex) when (ex is SecretStoreException or DllNotFoundException or EntryPointNotFoundException)
        {
            return $"The key could not be saved in {store.Name}: {ex.Message}";
        }
    }

    /// <summary>Removes the saved key of this address, if there is one.</summary>
    public static bool Forget(Uri url)
    {
        try { return Current?.Delete(Service, AccountFor(url)) ?? false; }
        catch (Exception ex) when (ex is SecretStoreException or DllNotFoundException or EntryPointNotFoundException) { return false; }
    }
}

public sealed class SecretStoreException(string message) : Exception(message);

internal interface ISecretBackend
{
    string Name { get; }
    string? Get(string service, string account);
    void Set(string service, string account, string secret);
    bool Delete(string service, string account);
}

// ---------------------------------------------------------------- Windows: Credential Manager

/// <summary>
/// Generic credentials named <c>RizzServer:&lt;address&gt;</c>. Windows encrypts them with DPAPI for the signed-in user;
/// they are visible (and removable) in Control Panel ▸ Credential Manager ▸ Windows Credentials.
/// </summary>
internal sealed class WindowsCredentialManager : ISecretBackend
{
    private const int CredTypeGeneric = 1;
    private const int CredPersistLocalMachine = 2;   // survives sign-out; still only readable by this user
    private const int ErrorNotFound = 1168;

    public string Name => "Windows Credential Manager";

    private static string Target(string service, string account) => $"{service}:{account}";

    public string? Get(string service, string account)
    {
        if (!CredReadW(Target(service, account), CredTypeGeneric, 0, out var handle))
        {
            var error = Marshal.GetLastWin32Error();
            return error == ErrorNotFound ? null : throw new SecretStoreException($"CredRead failed (error {error}).");
        }
        try
        {
            var cred = Marshal.PtrToStructure<Credential>(handle);
            return cred.CredentialBlobSize == 0 ? "" : Marshal.PtrToStringUni(cred.CredentialBlob, (int)cred.CredentialBlobSize / 2);
        }
        finally { CredFree(handle); }
    }

    public void Set(string service, string account, string secret)
    {
        var blob = Encoding.Unicode.GetBytes(secret);
        var blobPtr = Marshal.AllocHGlobal(blob.Length);
        try
        {
            Marshal.Copy(blob, 0, blobPtr, blob.Length);
            var cred = new Credential
            {
                Type = CredTypeGeneric,
                TargetName = Target(service, account),
                Comment = "API key of a RizzServer service, saved by the RizzServer desktop app",
                CredentialBlobSize = (uint)blob.Length,
                CredentialBlob = blobPtr,
                Persist = CredPersistLocalMachine,
                UserName = account,
            };
            if (!CredWriteW(ref cred, 0)) throw new SecretStoreException($"CredWrite failed (error {Marshal.GetLastWin32Error()}).");
        }
        finally
        {
            Array.Clear(blob);
            Marshal.FreeHGlobal(blobPtr);
        }
    }

    public bool Delete(string service, string account)
    {
        if (CredDeleteW(Target(service, account), CredTypeGeneric, 0)) return true;
        var error = Marshal.GetLastWin32Error();
        return error == ErrorNotFound ? false : throw new SecretStoreException($"CredDelete failed (error {error}).");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public int Flags;
        public int Type;
        public string TargetName;
        public string? Comment;
        public long LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public int Persist;
        public int AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredReadW(string target, int type, int flags, out IntPtr credential);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWriteW(ref Credential credential, int flags);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDeleteW(string target, int type, int flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr buffer);
}

// ---------------------------------------------------------------- macOS: Keychain

/// <summary>
/// Generic passwords in the login Keychain (service <c>RizzServer</c>, account = the address), visible in
/// Keychain Access. macOS may ask once to allow RizzServer to use the item, again after the app is replaced by a new build.
/// </summary>
internal sealed class MacKeychain : ISecretBackend
{
    private const string Security = "/System/Library/Frameworks/Security.framework/Security";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const int ErrSecItemNotFound = -25300;

    public string Name => "the macOS Keychain";

    public string? Get(string service, string account)
    {
        var s = Encoding.UTF8.GetBytes(service);
        var a = Encoding.UTF8.GetBytes(account);
        var status = SecKeychainFindGenericPassword(IntPtr.Zero, (uint)s.Length, s, (uint)a.Length, a, out var length, out var data, IntPtr.Zero);
        if (status == ErrSecItemNotFound) return null;
        Check(status, "read");
        try { return length == 0 ? "" : Marshal.PtrToStringUTF8(data, (int)length); }
        finally { SecKeychainItemFreeContent(IntPtr.Zero, data); }
    }

    public void Set(string service, string account, string secret)
    {
        var s = Encoding.UTF8.GetBytes(service);
        var a = Encoding.UTF8.GetBytes(account);
        var p = Encoding.UTF8.GetBytes(secret);
        try
        {
            var status = SecKeychainFindGenericPasswordItem(IntPtr.Zero, (uint)s.Length, s, (uint)a.Length, a, IntPtr.Zero, IntPtr.Zero, out var item);
            if (status == 0)
            {
                try { Check(SecKeychainItemModifyAttributesAndData(item, IntPtr.Zero, (uint)p.Length, p), "update"); }
                finally { CFRelease(item); }
                return;
            }
            if (status != ErrSecItemNotFound) Check(status, "read");
            Check(SecKeychainAddGenericPassword(IntPtr.Zero, (uint)s.Length, s, (uint)a.Length, a, (uint)p.Length, p, IntPtr.Zero), "save");
        }
        finally { Array.Clear(p); }
    }

    public bool Delete(string service, string account)
    {
        var s = Encoding.UTF8.GetBytes(service);
        var a = Encoding.UTF8.GetBytes(account);
        var status = SecKeychainFindGenericPasswordItem(IntPtr.Zero, (uint)s.Length, s, (uint)a.Length, a, IntPtr.Zero, IntPtr.Zero, out var item);
        if (status == ErrSecItemNotFound) return false;
        Check(status, "read");
        try { Check(SecKeychainItemDelete(item), "delete"); return true; }
        finally { CFRelease(item); }
    }

    private static void Check(int status, string action)
    {
        if (status != 0) throw new SecretStoreException($"Keychain {action} failed (OSStatus {status}).");
    }

    [DllImport(Security)]
    private static extern int SecKeychainFindGenericPassword(IntPtr keychain, uint serviceLength, byte[] service, uint accountLength, byte[] account,
        out uint passwordLength, out IntPtr passwordData, IntPtr itemRef);

    [DllImport(Security, EntryPoint = "SecKeychainFindGenericPassword")]
    private static extern int SecKeychainFindGenericPasswordItem(IntPtr keychain, uint serviceLength, byte[] service, uint accountLength, byte[] account,
        IntPtr passwordLength, IntPtr passwordData, out IntPtr itemRef);

    [DllImport(Security)]
    private static extern int SecKeychainAddGenericPassword(IntPtr keychain, uint serviceLength, byte[] service, uint accountLength, byte[] account,
        uint passwordLength, byte[] password, IntPtr itemRef);

    [DllImport(Security)]
    private static extern int SecKeychainItemModifyAttributesAndData(IntPtr item, IntPtr attributes, uint length, byte[] data);

    [DllImport(Security)]
    private static extern int SecKeychainItemDelete(IntPtr item);

    [DllImport(Security)]
    private static extern int SecKeychainItemFreeContent(IntPtr attributes, IntPtr data);

    [DllImport(CoreFoundation)]
    private static extern void CFRelease(IntPtr cf);
}

// ---------------------------------------------------------------- Linux: Secret Service (libsecret)

/// <summary>
/// The freedesktop Secret Service (GNOME Keyring, KWallet, KeePassXC) through libsecret, which desktop distributions
/// install by default. Items use the schema <c>com.rizzdaddysolutions.RizzServer.ApiKey</c> with the attributes
/// <c>service</c> and <c>account</c>, and appear in Passwords and Keys (Seahorse) as "RizzServer API key (address)".
/// Only the non-variadic libsecret calls are used, so they can be called through P/Invoke.
/// </summary>
internal sealed class LibSecret : ISecretBackend
{
    private const string Lib = "libsecret-1.so.0";
    private const string GLib = "libglib-2.0.so.0";
    private const string SchemaName = "com.rizzdaddysolutions.RizzServer.ApiKey";

    private readonly IntPtr _schema;
    private readonly IntPtr _strHash;
    private readonly IntPtr _strEqual;

    private LibSecret(IntPtr schema, IntPtr strHash, IntPtr strEqual)
    {
        _schema = schema;
        _strHash = strHash;
        _strEqual = strEqual;
    }

    public string Name => "the desktop keyring (Secret Service)";

    public static LibSecret? TryCreate()
    {
        if (!NativeLibrary.TryLoad(Lib, out _) || !NativeLibrary.TryLoad(GLib, out var glib)) return null;
        if (!NativeLibrary.TryGetExport(glib, "g_str_hash", out var hash) || !NativeLibrary.TryGetExport(glib, "g_str_equal", out var equal)) return null;
        return new LibSecret(BuildSchema(), hash, equal);
    }

    /// <summary>
    /// SecretSchema { const gchar *name; SecretSchemaFlags flags; SecretSchemaAttribute attributes[32]; gint reserved; gpointer reserved1..7; }
    /// with SecretSchemaAttribute { const gchar *name; SecretSchemaAttributeType type; }. Allocated once and kept for the process.
    /// </summary>
    private static IntPtr BuildSchema()
    {
        var ptr = IntPtr.Size;
        var attrSize = ptr * 2;                                  // pointer + enum, padded to pointer alignment
        var size = ptr * 2 + attrSize * 32 + ptr + ptr * 7;
        var schema = Marshal.AllocHGlobal(size);
        for (var i = 0; i < size; i++) Marshal.WriteByte(schema, i, 0);
        Marshal.WriteIntPtr(schema, 0, Marshal.StringToCoTaskMemUTF8(SchemaName));
        Marshal.WriteInt32(schema, ptr, 0);                      // SECRET_SCHEMA_NONE
        var attrs = ptr * 2;
        Marshal.WriteIntPtr(schema, attrs, Marshal.StringToCoTaskMemUTF8("service"));
        Marshal.WriteInt32(schema, attrs + ptr, 0);              // SECRET_SCHEMA_ATTRIBUTE_STRING
        Marshal.WriteIntPtr(schema, attrs + attrSize, Marshal.StringToCoTaskMemUTF8("account"));
        Marshal.WriteInt32(schema, attrs + attrSize + ptr, 0);
        return schema;                                           // the third entry stays NULL: end of the list
    }

    public string? Get(string service, string account) => WithAttributes(service, account, table =>
    {
        var result = secret_password_lookupv_sync(_schema, table, IntPtr.Zero, out var error);
        ThrowIfError(error, "read");
        if (result == IntPtr.Zero) return null;
        try { return Marshal.PtrToStringUTF8(result); }
        finally { secret_password_free(result); }
    });

    public void Set(string service, string account, string secret) => WithAttributes(service, account, table =>
    {
        var label = Marshal.StringToCoTaskMemUTF8($"RizzServer API key ({account})");
        var password = Marshal.StringToCoTaskMemUTF8(secret);
        try
        {
            var ok = secret_password_storev_sync(_schema, table, IntPtr.Zero, label, password, IntPtr.Zero, out var error);
            ThrowIfError(error, "save");
            if (!ok) throw new SecretStoreException("the keyring refused the key.");
            return (string?)null;
        }
        finally
        {
            Marshal.FreeCoTaskMem(label);
            Clear(password, secret.Length * 4);
            Marshal.FreeCoTaskMem(password);
        }
    });

    public bool Delete(string service, string account) => WithAttributes(service, account, table =>
    {
        var removed = secret_password_clearv_sync(_schema, table, IntPtr.Zero, out var error);
        ThrowIfError(error, "delete");
        return removed;
    });

    private T WithAttributes<T>(string service, string account, Func<IntPtr, T> action)
    {
        var keys = new[] { Marshal.StringToCoTaskMemUTF8("service"), Marshal.StringToCoTaskMemUTF8("account") };
        var values = new[] { Marshal.StringToCoTaskMemUTF8(service), Marshal.StringToCoTaskMemUTF8(account) };
        var table = g_hash_table_new(_strHash, _strEqual);
        try
        {
            for (var i = 0; i < keys.Length; i++) g_hash_table_insert(table, keys[i], values[i]);
            return action(table);
        }
        finally
        {
            g_hash_table_unref(table);   // created without free functions: the strings are ours to free
            foreach (var p in keys.Concat(values)) Marshal.FreeCoTaskMem(p);
        }
    }

    private static void Clear(IntPtr p, int maxBytes)
    {
        for (var i = 0; i < maxBytes && Marshal.ReadByte(p, i) != 0; i++) Marshal.WriteByte(p, i, 0);
    }

    /// <summary>GError { GQuark domain; gint code; gchar *message; }</summary>
    private static void ThrowIfError(IntPtr error, string action)
    {
        if (error == IntPtr.Zero) return;
        var message = Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(error, 8)) ?? "unknown error";
        g_error_free(error);
        throw new SecretStoreException($"Keyring {action} failed: {message}");
    }

    [DllImport(Lib)]
    private static extern IntPtr secret_password_lookupv_sync(IntPtr schema, IntPtr attributes, IntPtr cancellable, out IntPtr error);

    [DllImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool secret_password_storev_sync(IntPtr schema, IntPtr attributes, IntPtr collection, IntPtr label, IntPtr password,
        IntPtr cancellable, out IntPtr error);

    [DllImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool secret_password_clearv_sync(IntPtr schema, IntPtr attributes, IntPtr cancellable, out IntPtr error);

    [DllImport(Lib)]
    private static extern void secret_password_free(IntPtr password);

    [DllImport(GLib)]
    private static extern IntPtr g_hash_table_new(IntPtr hashFunc, IntPtr keyEqualFunc);

    [DllImport(GLib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool g_hash_table_insert(IntPtr table, IntPtr key, IntPtr value);

    [DllImport(GLib)]
    private static extern void g_hash_table_unref(IntPtr table);

    [DllImport(GLib)]
    private static extern void g_error_free(IntPtr error);
}
