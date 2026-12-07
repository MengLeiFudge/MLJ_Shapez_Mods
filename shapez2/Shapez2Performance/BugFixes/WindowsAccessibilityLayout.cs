using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace Shapez2Performance;

internal static class WindowsAccessibilityLayout
{
    internal readonly struct Layout
    {
        internal readonly IntPtr Manager;
        internal readonly IntPtr WindowState;
        internal readonly int RegisteredOffset;
        internal readonly int WindowOffset;

        internal Layout(IntPtr manager, IntPtr windowState, int registeredOffset, int windowOffset)
        {
            Manager = manager;
            WindowState = windowState;
            RegisteredOffset = registeredOffset;
            WindowOffset = windowOffset;
        }

        internal bool Matches(Layout other) => Manager == other.Manager && WindowState == other.WindowState &&
            RegisteredOffset == other.RegisteredOffset && WindowOffset == other.WindowOffset;
    }

    private readonly struct Section
    {
        internal readonly int Rva;
        internal readonly int Size;
        internal readonly uint Characteristics;

        internal Section(int rva, int size, uint characteristics)
        {
            Rva = rva;
            Size = size;
            Characteristics = characteristics;
        }

        internal bool Contains(int address, int length) => address >= Rva && length <= Size && address - Rva <= Size - length;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryRegion
    {
        internal IntPtr BaseAddress;
        internal IntPtr AllocationBase;
        internal uint AllocationProtect;
        internal UIntPtr Size;
        internal uint State;
        internal uint Protect;
        internal uint Type;
    }

    private static readonly IntPtr Process = GetCurrentProcess();

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    internal static extern IntPtr GetModuleHandleW(string moduleName);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Ansi)]
    private static extern IntPtr GetProcAddress(IntPtr module, string name);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, [Out] byte[] buffer, UIntPtr size, out UIntPtr read);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WriteProcessMemory(IntPtr process, IntPtr address, byte[] buffer, UIntPtr size, out UIntPtr written);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern UIntPtr VirtualQuery(IntPtr address, out MemoryRegion information, UIntPtr length);

    internal static bool TryFind(out Layout layout)
    {
        layout = default;
        IntPtr player = GetModuleHandleW("UnityPlayer.dll");
        IntPtr uia = GetModuleHandleW("UIAutomationCore.dll");
        if (player == IntPtr.Zero || uia == IntPtr.Zero || !TryReadImage(player, out var text, out var data, out int importsRva, out var imports))
            return false;

        int disconnect = FindImport(imports, importsRva, GetProcAddress(uia, "UiaDisconnectAllProviders"));
        int register = FindImport(imports, importsRva, GetProcAddress(uia, "UiaReturnRawElementProvider"));
        return disconnect != 0 && register != 0 && TryFindLayout(player, text, data, disconnect, register, out layout);
    }

    private static bool TryReadImage(IntPtr player, out Section text, out Section data, out int importsRva, out byte[] imports)
    {
        text = data = default;
        importsRva = 0;
        imports = Array.Empty<byte>();
        var header = new byte[4096];
        if (!Read(player, header) || Read16(header, 0) != 0x5a4d)
            return false;
        int pe = Read32(header, 0x3c);
        if (pe < 64 || pe > header.Length - 24 || Read32(header, pe) != 0x4550 || Read16(header, pe + 4) != 0x8664)
            return false;

        int count = Read16(header, pe + 6);
        int optionalSize = Read16(header, pe + 20);
        int optional = pe + 24;
        int sections = optional + optionalSize;
        if (optionalSize < 216 || sections > header.Length || count > (header.Length - sections) / 40 ||
            Read16(header, optional) != 0x20b || Read32(header, optional + 108) < 13)
            return false;
        int imageSize = Read32(header, optional + 56);
        if (imageSize <= 0 || imageSize > 128 * 1024 * 1024)
            return false;

        var importSection = default(Section);
        for (int offset = sections; offset < sections + count * 40; offset += 40)
        {
            var section = new Section(Read32(header, offset + 12), Read32(header, offset + 8), unchecked((uint)Read32(header, offset + 36)));
            if (section.Rva <= 0 || section.Size <= 0 || section.Size > imageSize || section.Rva > imageSize - section.Size)
                return false;
            switch (Encoding.ASCII.GetString(header, offset, 8).TrimEnd('\0'))
            {
                case ".text": text = section; break;
                case ".data": data = section; break;
                case ".rdata": importSection = section; break;
            }
        }
        if ((text.Characteristics & 0xe0000020u) != 0x60000020u ||
            (data.Characteristics & 0xe0000040u) != 0xc0000040u ||
            (importSection.Characteristics & 0xe0000040u) != 0x40000040u)
            return false;

        importsRva = Read32(header, optional + 208);
        int importsSize = Read32(header, optional + 212);
        if (importsSize < 16 || importsSize > 65536 || (importsSize & 7) != 0 || !importSection.Contains(importsRva, importsSize))
            return false;
        imports = new byte[importsSize];
        return Read(IntPtr.Add(player, importsRva), imports);
    }

    private static int FindImport(byte[] imports, int importsRva, IntPtr method)
    {
        if (method == IntPtr.Zero)
            return 0;
        int result = 0;
        for (int slot = 0; slot < imports.Length; slot += 8)
        {
            if (BinaryPrimitives.ReadInt64LittleEndian(imports.AsSpan(slot, 8)) != method.ToInt64())
                continue;
            if (result != 0)
                return 0;
            result = importsRva + slot;
        }
        return result;
    }

    private static bool TryFindLayout(IntPtr player, Section text, Section data, int disconnect, int register, out Layout layout)
    {
        layout = default;
        var code = new byte[text.Size];
        if (!Read(IntPtr.Add(player, text.Rva), code))
            return false;

        int registerCall = -1;
        for (int i = Array.IndexOf(code, (byte)0xff); i >= 0 && i <= code.Length - 6; i = Array.IndexOf(code, (byte)0xff, i + 1))
        {
            if (code[i + 1] != 0x15 && code[i + 1] != 0x25)
                continue;
            long target = RipTarget(code, text.Rva, i + 2);
            if (target == disconnect)
            {
                if (code[i + 1] != 0x15 || !TryMatchCleanup(code, text.Rva, data, i, register, player, out var candidate) ||
                    (layout.Manager != IntPtr.Zero && !layout.Matches(candidate)))
                    return false;
                layout = candidate;
            }
            if (target == register && code[i + 1] == 0x15 &&
                Matches(code, i + 6, RegisterPrefix) &&
                (Matches(code, i + 13, StoreRegistration) || Matches(code, i + 13, SaveResultAndStoreRegistration)))
            {
                if (registerCall >= 0)
                    return false;
                registerCall = i;
            }
        }
        if (layout.Manager == IntPtr.Zero || registerCall < 0)
            return false;
        int store = Matches(code, registerCall + 13, SaveResultAndStoreRegistration) ? registerCall + 16 : registerCall + 13;
        return RipTarget(code, text.Rva, registerCall + 9) == layout.Manager.ToInt64() - player.ToInt64() &&
            code[store + 3] == layout.RegisteredOffset;
    }

    // 只允许匹配已识别的 x64 指令结构。问号代表 RIP 位移或从指令读取的字段偏移。
    private static readonly int[] RegisterPrefix = Bytes("48 8b 0d ?? ?? ?? ??");
    private static readonly int[] StoreRegistration = Bytes("44 88 69 ??");
    private static readonly int[] SaveResultAndStoreRegistration = Bytes("48 8b d8 44 88 69 ??");
    private static readonly int[] CleanupLeaf = Bytes("48 83 ec 28 48 8b 05 ?? ?? ?? ?? 80 78 ?? 00 74 32 48 8b 05 ?? ?? ?? ?? c6 40 ?? 00");
    private static readonly int[] CleanupImmediate = Bytes("48 8b 05 ?? ?? ?? ?? 4c 89 74 24 58 80 78 ?? 00 74 2d 48 8b 05 ?? ?? ?? ?? c6 40 ?? 00");
    private static readonly int[] CleanupRegister = Bytes("33 db 48 89 1d ?? ?? ?? ?? 48 89 1d ?? ?? ?? ?? 88 1d ?? ?? ?? ?? 48 8b 05 ?? ?? ?? ?? 38 58 ?? 74 2c 48 8b 05 ?? ?? ?? ?? 88 58 ??");
    private static readonly int[] ClearProvider = Bytes("48 8b 0d ?? ?? ?? ?? 45 33 c9 45 33 c0 33 d2 48 8b 89 ?? ?? ?? ??");
    private static readonly int[] CallImport = Bytes("ff 15 ?? ?? ?? ??");
    private static readonly int[] JumpImportAndReturn = Bytes("48 83 c4 28 48 ff 25 ?? ?? ?? ?? 48 83 c4 28 c3");

    private static bool TryMatchCleanup(byte[] code, int textRva, Section data, int call, int register, IntPtr player, out Layout layout)
    {
        layout = default;
        bool leaf = Matches(code, call - CleanupLeaf.Length, CleanupLeaf);
        bool usesRegister = !leaf && Matches(code, call - CleanupRegister.Length, CleanupRegister);
        if (!leaf && !usesRegister && !Matches(code, call - CleanupImmediate.Length, CleanupImmediate))
            return false;
        int clearProvider = call + 6;
        int unregister = clearProvider + ClearProvider.Length;
        if (!Matches(code, clearProvider, ClearProvider) ||
            (leaf ? !Matches(code, unregister, JumpImportAndReturn) : !Matches(code, unregister, CallImport)) ||
            RipTarget(code, textRva, unregister + (leaf ? 7 : 2)) != register)
            return false;

        int start = call - (leaf ? CleanupLeaf.Length : usesRegister ? CleanupRegister.Length : CleanupImmediate.Length);
        long manager = RipTarget(code, textRva, start + (leaf ? 7 : usesRegister ? 25 : 3));
        long window = RipTarget(code, textRva, clearProvider + 3);
        int registered = code[call - (usesRegister ? 1 : 2)];
        int handle = Read32(code, clearProvider + 18);
        if (manager != RipTarget(code, textRva, call - (usesRegister ? 7 : 8)) || manager == window ||
            manager != (int)manager || window != (int)window || !data.Contains((int)manager, 8) || !data.Contains((int)window, 8) ||
            (manager & 7) != 0 || (window & 7) != 0 || registered < 1 || registered >= 128 ||
            code[start + (leaf ? 13 : usesRegister ? 31 : 14)] != registered || handle < 8 || handle > 4096 || (handle & 7) != 0)
            return false;

        layout = new Layout(IntPtr.Add(player, (int)manager), IntPtr.Add(player, (int)window), registered, handle);
        return true;
    }

    private static int[] Bytes(string pattern) => Array.ConvertAll(pattern.Split(' '), word => word == "??" ? -1 : Convert.ToInt32(word, 16));

    private static bool Matches(byte[] code, int start, int[] pattern)
    {
        if (start < 0 || start > code.Length - pattern.Length)
            return false;
        for (int i = 0; i < pattern.Length; i++)
            if (pattern[i] >= 0 && code[start + i] != pattern[i])
                return false;
        return true;
    }

    private static ushort Read16(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset, 2));
    private static int Read32(byte[] bytes, int offset) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset, 4));
    private static long RipTarget(byte[] bytes, int section, int operand) => (long)section + operand + 4 + Read32(bytes, operand);

    private static bool Read(IntPtr address, byte[] bytes) => ReadProcessMemory(Process, address, bytes, (UIntPtr)(uint)bytes.Length, out var read) && read.ToUInt64() == (uint)bytes.Length;

    internal static bool TryReadPointer(IntPtr address, out IntPtr pointer)
    {
        var bytes = new byte[8];
        bool success = Read(address, bytes);
        pointer = success ? new IntPtr(BinaryPrimitives.ReadInt64LittleEndian(bytes)) : IntPtr.Zero;
        return success;
    }

    internal static bool TryReadByte(IntPtr address, out byte value)
    {
        var bytes = new byte[1];
        bool success = Read(address, bytes);
        value = bytes[0];
        return success;
    }

    internal static bool TryClearRegistration(IntPtr address)
    {
        const uint memCommit = 0x1000;
        const uint pageReadWrite = 0x04;
        var size = (UIntPtr)(uint)Marshal.SizeOf<MemoryRegion>();
        var one = (UIntPtr)1u;
        return VirtualQuery(address, out var region, size) == size && region.State == memCommit && region.Protect == pageReadWrite &&
            TryReadByte(address, out byte current) && current == 1 &&
            WriteProcessMemory(Process, address, new byte[1], one, out var written) && written == one;
    }
}
