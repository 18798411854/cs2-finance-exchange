param(
    [Parameter(Mandatory = $true)]
    [string]$Database,
    [string]$Sql = "",
    [string]$SqlFile = ""
)

$ErrorActionPreference = "Stop"

if (![string]::IsNullOrWhiteSpace($SqlFile)) {
    $Sql = [System.IO.File]::ReadAllText((Resolve-Path -LiteralPath $SqlFile).Path)
}
elseif ([string]::IsNullOrWhiteSpace($Sql)) {
    throw "Pass -Sql or -SqlFile."
}

if (-not ("WinSqliteNative" -as [type])) {
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class WinSqliteNative
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ExecCallback(IntPtr unused, int count, IntPtr values, IntPtr names);

    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_open", CallingConvention = CallingConvention.Cdecl)]
    private static extern int Open(byte[] filename, out IntPtr database);

    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_close", CallingConvention = CallingConvention.Cdecl)]
    private static extern int Close(IntPtr database);

    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_exec", CallingConvention = CallingConvention.Cdecl)]
    private static extern int Exec(IntPtr database, byte[] sql, ExecCallback callback, IntPtr argument, out IntPtr error);

    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_free", CallingConvention = CallingConvention.Cdecl)]
    private static extern void Free(IntPtr pointer);

    public static void Run(string path, string sql)
    {
        IntPtr database;
        int result = Open(Utf8Z(path), out database);
        if (result != 0)
        {
            throw new Exception("sqlite3_open failed: " + result);
        }

        ExecCallback callback = delegate(IntPtr unused, int count, IntPtr values, IntPtr names)
        {
            string line = "";
            for (int i = 0; i < count; i++)
            {
                if (i > 0)
                {
                    line += " | ";
                }

                IntPtr namePointer = Marshal.ReadIntPtr(names, i * IntPtr.Size);
                IntPtr valuePointer = Marshal.ReadIntPtr(values, i * IntPtr.Size);
                string name = ReadUtf8(namePointer);
                string value = valuePointer == IntPtr.Zero ? "NULL" : ReadUtf8(valuePointer);
                line += name + "=" + value;
            }

            Console.WriteLine(line);
            return 0;
        };

        IntPtr error;
        result = Exec(database, Utf8Z(sql), callback, IntPtr.Zero, out error);
        if (result != 0)
        {
            string message = error == IntPtr.Zero ? "unknown error" : ReadUtf8(error);
            if (error != IntPtr.Zero)
            {
                Free(error);
            }

            Close(database);
            throw new Exception("sqlite3_exec failed: " + message);
        }

        Close(database);
    }

    private static string ReadUtf8(IntPtr pointer)
    {
        int length = 0;
        while (Marshal.ReadByte(pointer, length) != 0)
        {
            length++;
        }

        byte[] bytes = new byte[length];
        Marshal.Copy(pointer, bytes, 0, length);
        return Encoding.UTF8.GetString(bytes);
    }

    private static byte[] Utf8Z(string value)
    {
        byte[] text = Encoding.UTF8.GetBytes(value);
        byte[] terminated = new byte[text.Length + 1];
        Buffer.BlockCopy(text, 0, terminated, 0, text.Length);
        return terminated;
    }
}
"@
}

if ([System.IO.Path]::IsPathRooted($Database)) {
    $resolved = (Resolve-Path -LiteralPath $Database).Path
}
else {
    $resolved = $Database
}

[WinSqliteNative]::Run($resolved, $Sql)
