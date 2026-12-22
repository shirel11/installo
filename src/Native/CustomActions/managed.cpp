// .NET custom actions. The user's assembly and the Installo managed host travel packed in a Binary stream (see ManagedActionPayload.cs for the
// format). At run time this code unpacks them into a fresh folder, starts "dotnet Installo.ManagedActions.dll <pipe>" there and serves the MSI
// session to that process over a private named pipe (see PipeProtocol.cs for the wire format). The .NET runtime never loads into msiexec.
//
// Security:
// - The folder is new and uniquely named. When this code runs as LocalSystem (deferred, no impersonation) it lives below the protected
//   %CommonProgramFiles%\Installo\Managed folder that only administrators and SYSTEM can write, so a user cannot swap a file before it runs.
//   Otherwise the code runs as the installing user, as does the managed code, so the user's temp folder is fine.
// - The pipe has a random name, one instance, rejects remote clients, grants access only to the account of this process, and the server checks
//   that the connected client is the process it started.
// - Only the log file handle is inherited by the child (PROC_THREAD_ATTRIBUTE_HANDLE_LIST).
#include "common.h"
#include "managed.h"

#include <sddl.h>
#include <shlobj.h>
#include <wincrypt.h>

#include <memory>

namespace installo::managed {
namespace {

constexpr char kMagic[8] = {'I', 'N', 'S', 'T', 'M', 'A', '0', '1'};
constexpr DWORD kConnectTimeoutMs = 120000;
constexpr DWORD kExitTimeoutMs = 30000;
constexpr uint32_t kMaxFrame = 64u * 1024u * 1024u;
const wchar_t* const kHostFile = L"Installo.ManagedActions.dll";
const wchar_t* const kHostLog = L"installo-host.log";

enum Op : uint8_t {
    kStart = 0x01,
    kGetProperty = 0x10,
    kSetProperty = 0x11,
    kLog = 0x12,
    kMessage = 0x13,
    kGetMode = 0x14,
    kSetMode = 0x15,
    kFormat = 0x16,
    kEvaluateCondition = 0x17,
    kGetTargetPath = 0x18,
    kSetTargetPath = 0x19,
    kGetFeatureState = 0x1A,
    kGetComponentState = 0x1B,
    kSetFeatureState = 0x1C,
    kDone = 0x7F,
    kOk = 0x80,
    kFail = 0x81,
};

class Handle {
public:
    Handle() = default;
    explicit Handle(HANDLE h) : h_(h) {}
    ~Handle() { Reset(); }
    Handle(const Handle&) = delete;
    Handle& operator=(const Handle&) = delete;
    HANDLE Get() const { return h_; }
    bool Valid() const { return h_ != nullptr && h_ != INVALID_HANDLE_VALUE; }
    void Reset(HANDLE h = nullptr) {
        if (Valid()) {
            CloseHandle(h_);
        }
        h_ = h;
    }

private:
    HANDLE h_ = nullptr;
};

uint32_t ReadU32(const std::string& bytes, size_t& at) {
    if (bytes.size() - at < 4 || at > bytes.size()) {
        Fail(L"The .NET custom action payload is truncated.");
    }
    uint32_t value = 0;
    memcpy(&value, bytes.data() + at, 4);
    at += 4;
    return value;
}

std::wstring ReadName(const std::string& bytes, size_t& at) {
    if (bytes.size() - at < 2 || at > bytes.size()) {
        Fail(L"The .NET custom action payload is truncated.");
    }
    uint16_t length = 0;
    memcpy(&length, bytes.data() + at, 2);
    at += 2;
    if (bytes.size() - at < length) {
        Fail(L"The .NET custom action payload is truncated.");
    }
    std::wstring name = FromUtf8(bytes.substr(at, length));
    at += length;
    return name;
}

// The SID string of the account of this process ("S-1-5-18" for LocalSystem).
std::wstring ProcessSid() {
    HANDLE raw = nullptr;
    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &raw)) {
        FailWin32(L"Could not open the process token", GetLastError());
    }
    Handle token(raw);
    DWORD size = 0;
    GetTokenInformation(token.Get(), TokenUser, nullptr, 0, &size);
    std::vector<BYTE> buffer(size);
    if (!GetTokenInformation(token.Get(), TokenUser, buffer.data(), size, &size)) {
        FailWin32(L"Could not read the process account", GetLastError());
    }
    LPWSTR text = nullptr;
    if (!ConvertSidToStringSidW(reinterpret_cast<TOKEN_USER*>(buffer.data())->User.Sid, &text)) {
        FailWin32(L"Could not convert the process account", GetLastError());
    }
    std::wstring sid = text;
    LocalFree(text);
    return sid;
}

void DeleteTree(const std::wstring& dir) {
    WIN32_FIND_DATAW data{};
    HANDLE find = FindFirstFileW((dir + L"\\*").c_str(), &data);
    if (find != INVALID_HANDLE_VALUE) {
        do {
            const std::wstring name = data.cFileName;
            if (name == L"." || name == L"..") {
                continue;
            }
            const std::wstring path = dir + L"\\" + name;
            const bool isLink = (data.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0;
            if ((data.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0 && !isLink) {
                DeleteTree(path);
            } else if ((data.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0) {
                RemoveDirectoryW(path.c_str());
            } else {
                SetFileAttributesW(path.c_str(), FILE_ATTRIBUTE_NORMAL);
                DeleteFileW(path.c_str());
            }
        } while (FindNextFileW(find, &data));
        FindClose(find);
    }
    RemoveDirectoryW(dir.c_str());
}

// A new folder for one run; deleted by the destructor.
class WorkFolder {
public:
    WorkFolder() {
        const std::wstring token = internal::NewToken();
        if (ProcessSid() == L"S-1-5-18") {
            PWSTR common = nullptr;
            const HRESULT hr = SHGetKnownFolderPath(FOLDERID_ProgramFilesCommon, 0, nullptr, &common);
            if (FAILED(hr)) {
                FailHr(L"Could not find the Common Files folder", hr);
            }
            const std::wstring base = std::wstring(common) + L"\\Installo";
            CoTaskMemFree(common);
            internal::ProtectedDirectory(base);
            internal::ProtectedDirectory(base + L"\\Managed");
            path_ = base + L"\\Managed\\" + token;
            internal::ProtectedDirectory(path_);
            parents_ = {base + L"\\Managed", base};
        } else {
            wchar_t temp[MAX_PATH + 1]{};
            if (GetTempPathW(MAX_PATH + 1, temp) == 0) {
                FailWin32(L"Could not find the temporary folder", GetLastError());
            }
            path_ = std::wstring(temp) + L"Installo-" + token;
            if (!CreateDirectoryW(path_.c_str(), nullptr)) {
                FailWin32(L"Could not create the folder " + path_, GetLastError());
            }
        }
    }
    ~WorkFolder() {
        if (!path_.empty()) {
            DeleteTree(path_);
        }
        // The shared parents go too once empty (RemoveDirectoryW fails while another action or product still uses them).
        for (const auto& parent : parents_) {
            RemoveDirectoryW(parent.c_str());
        }
    }
    WorkFolder(const WorkFolder&) = delete;
    WorkFolder& operator=(const WorkFolder&) = delete;
    const std::wstring& Path() const { return path_; }

private:
    std::wstring path_;
    std::vector<std::wstring> parents_;
};

void WriteNewFile(const std::wstring& path, const std::string& bytes) {
    Handle file(CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, nullptr));
    if (!file.Valid()) {
        FailWin32(L"Could not create " + path, GetLastError());
    }
    DWORD written = 0;
    if (!bytes.empty() && (!WriteFile(file.Get(), bytes.data(), static_cast<DWORD>(bytes.size()), &written, nullptr) || written != bytes.size())) {
        FailWin32(L"Could not write " + path, GetLastError());
    }
}

void Unpack(const Payload& payload, const std::wstring& dir) {
    for (const auto& [name, content] : payload.files) {
        for (size_t slash = name.find(L'\\'); slash != std::wstring::npos; slash = name.find(L'\\', slash + 1)) {
            const std::wstring sub = dir + L"\\" + name.substr(0, slash);
            if (!CreateDirectoryW(sub.c_str(), nullptr) && GetLastError() != ERROR_ALREADY_EXISTS) {
                FailWin32(L"Could not create the folder " + sub, GetLastError());
            }
        }
        WriteNewFile(dir + L"\\" + name, content);
    }
}

// dotnet.exe of the machine's native architecture: the install location registered by the .NET installers, then Program Files.
std::wstring FindDotnet() {
    // IsWow64Process2 exists from Windows 10 1709; load it dynamically so the DLL still loads on older systems.
    USHORT process = 0;
    USHORT native = 0;
    std::wstring arch = L"x64";
    using IsWow64Process2Fn = BOOL(WINAPI*)(HANDLE, USHORT*, USHORT*);
    const auto isWow64Process2 = reinterpret_cast<IsWow64Process2Fn>(
        reinterpret_cast<void*>(GetProcAddress(GetModuleHandleW(L"kernel32.dll"), "IsWow64Process2")));
    if (isWow64Process2 != nullptr && isWow64Process2(GetCurrentProcess(), &process, &native)) {
        arch = native == IMAGE_FILE_MACHINE_ARM64 ? L"arm64" : native == IMAGE_FILE_MACHINE_I386 ? L"x86" : L"x64";
    }

    std::vector<std::wstring> candidates;
    for (const std::wstring& a : {arch, std::wstring(L"x64")}) {
        const std::wstring key = L"SOFTWARE\\dotnet\\Setup\\InstalledVersions\\" + a;
        wchar_t location[MAX_PATH]{};
        DWORD size = sizeof(location);
        if (RegGetValueW(HKEY_LOCAL_MACHINE, key.c_str(), L"InstallLocation", RRF_RT_REG_SZ | RRF_SUBKEY_WOW6432KEY, nullptr, location, &size) == ERROR_SUCCESS) {
            std::wstring dir = location;
            if (!dir.empty() && dir.back() != L'\\') {
                dir += L'\\';
            }
            candidates.push_back(dir + L"dotnet.exe");
        }
    }
    wchar_t programFiles[MAX_PATH]{};
    if (GetEnvironmentVariableW(L"ProgramW6432", programFiles, MAX_PATH) > 0 || GetEnvironmentVariableW(L"ProgramFiles", programFiles, MAX_PATH) > 0) {
        candidates.push_back(std::wstring(programFiles) + L"\\dotnet\\dotnet.exe");
    }

    for (const auto& candidate : candidates) {
        const DWORD attributes = GetFileAttributesW(candidate.c_str());
        if (attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_DIRECTORY) == 0) {
            return candidate;
        }
    }
    return L"";
}

// Blocking read or write on an overlapped pipe handle.
bool PipeIo(HANDLE pipe, bool write, void* buffer, DWORD size) {
    DWORD done = 0;
    while (done < size) {
        OVERLAPPED ov{};
        Handle event(CreateEventW(nullptr, TRUE, FALSE, nullptr));
        ov.hEvent = event.Get();
        DWORD count = 0;
        char* at = static_cast<char*>(buffer) + done;
        const BOOL ok = write ? WriteFile(pipe, at, size - done, nullptr, &ov) : ReadFile(pipe, at, size - done, nullptr, &ov);
        if (!ok && GetLastError() != ERROR_IO_PENDING) {
            return false;
        }
        if (!GetOverlappedResult(pipe, &ov, &count, TRUE) || count == 0) {
            return false;
        }
        done += count;
    }
    return true;
}

bool ReadFrame(HANDLE pipe, std::string& payload) {
    uint32_t length = 0;
    if (!PipeIo(pipe, false, &length, 4) || length == 0 || length > kMaxFrame) {
        return false;
    }
    payload.assign(length, '\0');
    return PipeIo(pipe, false, payload.data(), length);
}

bool WriteFrame(HANDLE pipe, const std::string& payload) {
    uint32_t length = static_cast<uint32_t>(payload.size());
    return PipeIo(pipe, true, &length, 4) && PipeIo(pipe, true, const_cast<char*>(payload.data()), length);
}

std::string ReadLog(const std::wstring& path) {
    try {
        std::string text = ReadAllBytes(path);
        if (text.size() > 4000) {
            text = text.substr(0, 4000) + "...";
        }
        return text;
    } catch (const Error&) {
        return "";
    }
}

}  // namespace

// ---- Frames ---------------------------------------------------------------------------------------------------------------------------

void FrameWriter::Int(int32_t value) {
    bytes_.append(reinterpret_cast<const char*>(&value), 4);
}

void FrameWriter::Text(const std::wstring& value) {
    const std::string utf8 = ToUtf8(value);
    Int(static_cast<int32_t>(utf8.size()));
    bytes_ += utf8;
}

int32_t FrameReader::Int() {
    if (bytes_.size() < at_ + 4) {
        Fail(L"A .NET custom action request is truncated.");
    }
    int32_t value = 0;
    memcpy(&value, bytes_.data() + at_, 4);
    at_ += 4;
    return value;
}

std::wstring FrameReader::Text() {
    const int32_t length = Int();
    if (length < 0 || bytes_.size() - at_ < static_cast<size_t>(length)) {
        Fail(L"A .NET custom action request is truncated.");
    }
    std::wstring value = FromUtf8(bytes_.substr(at_, static_cast<size_t>(length)));
    at_ += static_cast<size_t>(length);
    return value;
}

// ---- Payload --------------------------------------------------------------------------------------------------------------------------

bool IsSafeRelativePath(const std::wstring& path) {
    if (path.empty() || path.size() > 200 || path.front() == L'\\' || path.back() == L'\\') {
        return false;
    }
    for (const auto& part : Split(path, L'\\')) {
        if (part.empty() || part == L"." || part == L".." || part.back() == L'.' || part.back() == L' ') {
            return false;
        }
        for (const wchar_t c : part) {
            if (c < 0x20 || wcschr(L"<>:\"/|?*", c) != nullptr) {
                return false;
            }
        }
    }
    return true;
}

Payload ParsePayload(const std::string& bytes) {
    if (bytes.size() < sizeof(kMagic) || memcmp(bytes.data(), kMagic, sizeof(kMagic)) != 0) {
        Fail(L"The .NET custom action payload is not valid (wrong header).");
    }
    size_t at = sizeof(kMagic);
    Payload payload;
    payload.assembly = ReadName(bytes, at);
    const uint32_t count = ReadU32(bytes, at);
    if (count == 0 || count > 10000) {
        Fail(L"The .NET custom action payload has an invalid file count.");
    }
    std::set<std::wstring> seen;
    for (uint32_t i = 0; i < count; ++i) {
        std::wstring name = ReadName(bytes, at);
        const uint32_t size = ReadU32(bytes, at);
        if (bytes.size() - at < size) {
            Fail(L"The .NET custom action payload is truncated.");
        }
        std::wstring lower = name;
        CharLowerBuffW(lower.data(), static_cast<DWORD>(lower.size()));
        if (!IsSafeRelativePath(name) || !seen.insert(lower).second) {
            Fail(L"The .NET custom action payload has an invalid file name: " + name);
        }
        payload.files.emplace_back(std::move(name), bytes.substr(at, size));
        at += size;
    }
    if (!IsSafeRelativePath(payload.assembly) || payload.assembly.find(L'\\') != std::wstring::npos ||
        seen.count([&] { std::wstring a = payload.assembly; CharLowerBuffW(a.data(), static_cast<DWORD>(a.size())); return a; }()) == 0) {
        Fail(L"The .NET custom action payload does not contain its assembly.");
    }
    return payload;
}

std::wstring ToBase64(const std::string& bytes) {
    DWORD size = 0;
    const DWORD flags = CRYPT_STRING_BASE64 | CRYPT_STRING_NOCRLF;
    if (!CryptBinaryToStringW(reinterpret_cast<const BYTE*>(bytes.data()), static_cast<DWORD>(bytes.size()), flags, nullptr, &size)) {
        FailWin32(L"Could not encode the .NET custom action", GetLastError());
    }
    std::wstring text(size, L'\0');
    if (!CryptBinaryToStringW(reinterpret_cast<const BYTE*>(bytes.data()), static_cast<DWORD>(bytes.size()), flags, text.data(), &size)) {
        FailWin32(L"Could not encode the .NET custom action", GetLastError());
    }
    text.resize(size);
    return text;
}

std::string FromBase64(const std::wstring& text) {
    DWORD size = 0;
    if (!CryptStringToBinaryW(text.c_str(), static_cast<DWORD>(text.size()), CRYPT_STRING_BASE64, nullptr, &size, nullptr, nullptr)) {
        FailWin32(L"Could not decode the .NET custom action", GetLastError());
    }
    std::string bytes(size, '\0');
    if (!CryptStringToBinaryW(text.c_str(), static_cast<DWORD>(text.size()), CRYPT_STRING_BASE64, reinterpret_cast<BYTE*>(bytes.data()), &size, nullptr, nullptr)) {
        FailWin32(L"Could not decode the .NET custom action", GetLastError());
    }
    bytes.resize(size);
    return bytes;
}

// ---- Host process -----------------------------------------------------------------------------------------------------------------------

UINT RunHost(const Payload& payload, const std::wstring& entry, const std::wstring& data, int flags, const RequestHandler& handle,
             const LogSink& log) {
    const std::wstring dotnet = FindDotnet();
    if (dotnet.empty()) {
        Fail(L"This installer runs .NET code, but the .NET runtime is not installed. Install the .NET Runtime (https://dot.net) and run the installer again.");
    }

    WorkFolder folder;
    Unpack(payload, folder.Path());

    // Private pipe: only this account, local clients only, one instance.
    const std::wstring pipeName = L"installo-ca-" + internal::NewToken();
    const std::wstring sddl = L"D:P(A;;GA;;;" + ProcessSid() + L")";
    PSECURITY_DESCRIPTOR descriptor = nullptr;
    if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl.c_str(), SDDL_REVISION_1, &descriptor, nullptr)) {
        FailWin32(L"Could not secure the pipe", GetLastError());
    }
    std::unique_ptr<void, decltype(&LocalFree)> descriptorOwner(descriptor, &LocalFree);
    SECURITY_ATTRIBUTES pipeSecurity{sizeof(pipeSecurity), descriptor, FALSE};
    Handle pipe(CreateNamedPipeW((L"\\\\.\\pipe\\" + pipeName).c_str(), PIPE_ACCESS_DUPLEX | FILE_FLAG_FIRST_PIPE_INSTANCE | FILE_FLAG_OVERLAPPED,
                                 PIPE_TYPE_BYTE | PIPE_READMODE_BYTE | PIPE_WAIT | PIPE_REJECT_REMOTE_CLIENTS, 1, 65536, 65536, 0, &pipeSecurity));
    if (!pipe.Valid()) {
        FailWin32(L"Could not create the pipe for the .NET custom action", GetLastError());
    }

    // Output of dotnet.exe (for example "You must install .NET") goes to a log file, the only handle the child inherits.
    const std::wstring logPath = folder.Path() + L"\\" + kHostLog;
    SECURITY_ATTRIBUTES inherit{sizeof(inherit), nullptr, TRUE};
    Handle logFile(CreateFileW(logPath.c_str(), GENERIC_WRITE, FILE_SHARE_READ, &inherit, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, nullptr));
    if (!logFile.Valid()) {
        FailWin32(L"Could not create " + logPath, GetLastError());
    }

    SIZE_T attributeSize = 0;
    InitializeProcThreadAttributeList(nullptr, 1, 0, &attributeSize);
    std::vector<BYTE> attributeBuffer(attributeSize);
    auto* attributes = reinterpret_cast<LPPROC_THREAD_ATTRIBUTE_LIST>(attributeBuffer.data());
    HANDLE inherited = logFile.Get();
    if (!InitializeProcThreadAttributeList(attributes, 1, 0, &attributeSize) ||
        !UpdateProcThreadAttribute(attributes, 0, PROC_THREAD_ATTRIBUTE_HANDLE_LIST, &inherited, sizeof(inherited), nullptr, nullptr)) {
        FailWin32(L"Could not prepare the .NET host process", GetLastError());
    }
    std::unique_ptr<std::remove_pointer_t<LPPROC_THREAD_ATTRIBUTE_LIST>, decltype(&DeleteProcThreadAttributeList)> attributeOwner(attributes, &DeleteProcThreadAttributeList);

    STARTUPINFOEXW startup{};
    startup.StartupInfo.cb = sizeof(startup);
    startup.StartupInfo.dwFlags = STARTF_USESTDHANDLES;
    startup.StartupInfo.hStdInput = nullptr;
    startup.StartupInfo.hStdOutput = logFile.Get();
    startup.StartupInfo.hStdError = logFile.Get();
    startup.lpAttributeList = attributes;
    std::wstring command = L"\"" + dotnet + L"\" \"" + folder.Path() + L"\\" + kHostFile + L"\" " + pipeName;
    PROCESS_INFORMATION info{};
    if (!CreateProcessW(nullptr, command.data(), nullptr, nullptr, TRUE, CREATE_NO_WINDOW | EXTENDED_STARTUPINFO_PRESENT, nullptr,
                        folder.Path().c_str(), &startup.StartupInfo, &info)) {
        FailWin32(L"Could not start " + dotnet, GetLastError());
    }
    Handle process(info.hProcess);
    Handle thread(info.hThread);
    logFile.Reset();

    auto failure = [&](const std::wstring& what) -> UINT {
        TerminateProcess(process.Get(), ERROR_INSTALL_FAILURE);
        WaitForSingleObject(process.Get(), kExitTimeoutMs);
        const std::string output = ReadLog(logPath);
        std::wstring message = what;
        if (output.find("You must install") != std::string::npos || output.find("framework") != std::string::npos) {
            message += L" The .NET runtime this action needs is not installed.";
        }
        if (!output.empty()) {
            message += L" Output of dotnet: " + FromUtf8(output);
        }
        Fail(message);
    };

    // Wait for the host to connect, or to exit (for example when the runtime is missing).
    OVERLAPPED ov{};
    Handle connected(CreateEventW(nullptr, TRUE, FALSE, nullptr));
    ov.hEvent = connected.Get();
    if (!ConnectNamedPipe(pipe.Get(), &ov)) {
        const DWORD error = GetLastError();
        if (error == ERROR_IO_PENDING) {
            HANDLE waits[] = {connected.Get(), process.Get()};
            const DWORD which = WaitForMultipleObjects(2, waits, FALSE, kConnectTimeoutMs);
            DWORD ignored = 0;
            if (which != WAIT_OBJECT_0 || !GetOverlappedResult(pipe.Get(), &ov, &ignored, FALSE)) {
                CancelIoEx(pipe.Get(), &ov);
                return failure(which == WAIT_TIMEOUT ? L"The .NET custom action host did not start in time." : L"The .NET custom action host stopped before it started.");
            }
        } else if (error != ERROR_PIPE_CONNECTED) {
            return failure(L"The .NET custom action host could not connect (" + Win32Message(error) + L").");
        }
    }

    ULONG client = 0;
    if (!GetNamedPipeClientProcessId(pipe.Get(), &client) || client != info.dwProcessId) {
        return failure(L"An unexpected process connected to the .NET custom action pipe.");
    }

    FrameWriter start(kStart);
    start.Text(payload.assembly);
    start.Text(entry);
    start.Text(data);
    start.Int(flags);
    if (!WriteFrame(pipe.Get(), start.Bytes())) {
        return failure(L"The .NET custom action host closed the connection.");
    }

    std::string request;
    while (ReadFrame(pipe.Get(), request)) {
        FrameReader reader(request);
        if (reader.Op() == kDone) {
            const int32_t result = reader.Int();
            WaitForSingleObject(process.Get(), kExitTimeoutMs);
            switch (result) {
                case ERROR_SUCCESS:
                case ERROR_NO_MORE_ITEMS:
                case ERROR_INSTALL_USEREXIT:
                case ERROR_INSTALL_FAILURE:
                case ERROR_FUNCTION_NOT_CALLED:
                    return static_cast<UINT>(result);
                default:
                    log(L"The .NET custom action returned " + std::to_wstring(result) + L", which is not an ActionResult; treated as a failure.");
                    return ERROR_INSTALL_FAILURE;
            }
        }

        FrameWriter reply(kOk);
        try {
            const UINT rc = handle(reader, reply);
            if (rc != ERROR_SUCCESS) {
                reply = FrameWriter(kFail);
                reply.Int(static_cast<int32_t>(rc));
                reply.Text(Win32Message(rc));
            }
        } catch (const Error& e) {
            reply = FrameWriter(kFail);
            reply.Int(ERROR_INVALID_DATA);
            reply.Text(e.message);
        }
        if (!WriteFrame(pipe.Get(), reply.Bytes())) {
            break;
        }
    }

    return failure(L"The .NET custom action host stopped without a result.");
}

// ---- MSI session ------------------------------------------------------------------------------------------------------------------------

namespace {

std::wstring FormatText(MSIHANDLE h, const std::wstring& text) {
    PMSIHANDLE record = MsiCreateRecord(0);
    MsiRecordSetStringW(record, 0, text.c_str());
    DWORD size = 0;
    wchar_t empty[1] = {};
    UINT rc = MsiFormatRecordW(h, record, empty, &size);
    if (rc != ERROR_MORE_DATA && rc != ERROR_SUCCESS) {
        FailWin32(L"Could not format text", rc);
    }
    std::wstring result(static_cast<size_t>(size) + 1, L'\0');
    size += 1;
    rc = MsiFormatRecordW(h, record, result.data(), &size);
    if (rc != ERROR_SUCCESS) {
        FailWin32(L"Could not format text", rc);
    }
    result.resize(size);
    return result;
}

template <typename Fn>
std::wstring ReadSized(Fn read) {
    DWORD size = 0;
    wchar_t empty[1] = {};
    UINT rc = read(empty, &size);
    if (rc == ERROR_SUCCESS) {
        return L"";
    }
    if (rc != ERROR_MORE_DATA) {
        throw static_cast<UINT>(rc);
    }
    std::wstring value(static_cast<size_t>(size) + 1, L'\0');
    size += 1;
    rc = read(value.data(), &size);
    if (rc != ERROR_SUCCESS) {
        throw static_cast<UINT>(rc);
    }
    value.resize(size);
    return value;
}

bool ParseInt(const std::wstring& text, int& value) {
    if (text.empty() || text.size() > 10) {
        return false;
    }
    size_t used = 0;
    try {
        value = std::stoi(text, &used);
    } catch (...) {
        return false;
    }
    return used == text.size();
}

// Answers one request of the host with the MSI API.
UINT HandleRequest(MSIHANDLE h, FrameReader& request, FrameWriter& reply) {
    try {
        switch (request.Op()) {
            case kGetProperty: {
                const std::wstring name = request.Text();
                reply.Text(ReadSized([&](wchar_t* b, DWORD* s) { return MsiGetPropertyW(h, name.c_str(), b, s); }));
                return ERROR_SUCCESS;
            }
            case kSetProperty: {
                const std::wstring name = request.Text();
                const std::wstring value = request.Text();
                return MsiSetPropertyW(h, name.c_str(), value.c_str());
            }
            case kLog: {
                PMSIHANDLE record = MsiCreateRecord(1);
                MsiRecordSetStringW(record, 0, L"[1]");
                MsiRecordSetStringW(record, 1, request.Text().c_str());
                MsiProcessMessage(h, INSTALLMESSAGE_INFO, record);
                return ERROR_SUCCESS;
            }
            case kMessage: {
                const int type = request.Int();
                const int count = request.Int();
                if (count < 0 || count > 64) {
                    return ERROR_INVALID_PARAMETER;
                }
                PMSIHANDLE record = MsiCreateRecord(count > 0 ? static_cast<UINT>(count - 1) : 0);
                for (int i = 0; i < count; ++i) {
                    const std::wstring field = request.Text();
                    int number = 0;
                    if (i > 0 && ParseInt(field, number)) {
                        MsiRecordSetInteger(record, static_cast<UINT>(i), number);
                    } else {
                        MsiRecordSetStringW(record, static_cast<UINT>(i), field.c_str());
                    }
                }
                const int result = MsiProcessMessage(h, static_cast<INSTALLMESSAGE>(type), record);
                if (result < 0) {
                    return ERROR_INVALID_PARAMETER;
                }
                reply.Int(result);
                return ERROR_SUCCESS;
            }
            case kGetMode:
                reply.Int(MsiGetMode(h, static_cast<MSIRUNMODE>(request.Int())) ? 1 : 0);
                return ERROR_SUCCESS;
            case kSetMode: {
                const int mode = request.Int();
                return MsiSetMode(h, static_cast<MSIRUNMODE>(mode), request.Int() != 0);
            }
            case kFormat:
                reply.Text(FormatText(h, request.Text()));
                return ERROR_SUCCESS;
            case kEvaluateCondition:
                reply.Int(static_cast<int32_t>(MsiEvaluateConditionW(h, request.Text().c_str())));
                return ERROR_SUCCESS;
            case kGetTargetPath: {
                const std::wstring folder = request.Text();
                reply.Text(ReadSized([&](wchar_t* b, DWORD* s) { return MsiGetTargetPathW(h, folder.c_str(), b, s); }));
                return ERROR_SUCCESS;
            }
            case kSetTargetPath: {
                const std::wstring folder = request.Text();
                const std::wstring path = request.Text();
                return MsiSetTargetPathW(h, folder.c_str(), path.c_str());
            }
            case kGetFeatureState:
            case kGetComponentState: {
                const std::wstring name = request.Text();
                INSTALLSTATE installed = INSTALLSTATE_UNKNOWN;
                INSTALLSTATE action = INSTALLSTATE_UNKNOWN;
                const UINT rc = request.Op() == kGetFeatureState ? MsiGetFeatureStateW(h, name.c_str(), &installed, &action)
                                                                 : MsiGetComponentStateW(h, name.c_str(), &installed, &action);
                if (rc == ERROR_SUCCESS) {
                    reply.Int(installed);
                    reply.Int(action);
                }
                return rc;
            }
            case kSetFeatureState: {
                const std::wstring name = request.Text();
                return MsiSetFeatureStateW(h, name.c_str(), static_cast<INSTALLSTATE>(request.Int()));
            }
            default:
                return ERROR_CALL_NOT_IMPLEMENTED;
        }
    } catch (UINT rc) {
        return rc;
    }
}

std::string ReadBinaryStream(MSIHANDLE h, const std::wstring& name) {
    PMSIHANDLE database = MsiGetActiveDatabase(h);
    PMSIHANDLE view;
    UINT rc = MsiDatabaseOpenViewW(database, L"SELECT `Data` FROM `Binary` WHERE `Name`=?", &view);
    if (rc != ERROR_SUCCESS) {
        FailWin32(L"Could not open the Binary table", rc);
    }
    PMSIHANDLE parameter = MsiCreateRecord(1);
    MsiRecordSetStringW(parameter, 1, name.c_str());
    PMSIHANDLE row;
    if ((rc = MsiViewExecute(view, parameter)) != ERROR_SUCCESS || (rc = MsiViewFetch(view, &row)) != ERROR_SUCCESS) {
        FailWin32(L"Could not find the Binary row " + name, rc);
    }
    std::string bytes;
    char buffer[65536];
    for (;;) {
        DWORD size = sizeof(buffer);
        rc = MsiRecordReadStream(row, 1, buffer, &size);
        if (rc != ERROR_SUCCESS) {
            FailWin32(L"Could not read the Binary row " + name, rc);
        }
        if (size == 0) {
            break;
        }
        bytes.append(buffer, size);
    }
    return bytes;
}

UINT Run(MSIHANDLE h, const std::wstring& action, const std::string& packed, const std::wstring& entry, const std::wstring& data, int flags) {
    const Payload payload = ParsePayload(packed);
    LogInfo(h, L"Running the .NET custom action " + entry + L" (" + action + L").");
    return RunHost(payload, entry, data, flags, [h](FrameReader& r, FrameWriter& w) { return HandleRequest(h, r, w); },
                   [h](const std::wstring& m) { LogInfo(h, m); });
}

}  // namespace

UINT RunImmediate(MSIHANDLE h, const wchar_t* exportName) {
    try {
        PMSIHANDLE database = MsiGetActiveDatabase(h);
        PMSIHANDLE view;
        UINT rc = MsiDatabaseOpenViewW(database, L"SELECT `Action`, `Binary`, `Entry` FROM `InstalloManagedAction` WHERE `Export`=?", &view);
        if (rc != ERROR_SUCCESS) {
            FailWin32(L"Could not open the InstalloManagedAction table", rc);
        }
        PMSIHANDLE parameter = MsiCreateRecord(1);
        MsiRecordSetStringW(parameter, 1, exportName);
        PMSIHANDLE row;
        if ((rc = MsiViewExecute(view, parameter)) != ERROR_SUCCESS || (rc = MsiViewFetch(view, &row)) != ERROR_SUCCESS) {
            FailWin32(std::wstring(L"No .NET custom action is registered for ") + exportName, rc);
        }
        const std::wstring action = internal::FetchString(row, 1);
        return Run(h, action, ReadBinaryStream(h, internal::FetchString(row, 2)), internal::FetchString(row, 3), L"", 0);
    } catch (const Error& e) {
        ReportError(h, e.message);
        return ERROR_INSTALL_FAILURE;
    }
}

UINT Schedule(MSIHANDLE h) {
    try {
        PMSIHANDLE database = MsiGetActiveDatabase(h);
        PMSIHANDLE view;
        UINT rc = MsiDatabaseOpenViewW(database, L"SELECT `Action`, `Binary`, `Entry`, `Data` FROM `InstalloManagedAction` WHERE `Deferred`='Yes'", &view);
        if (rc != ERROR_SUCCESS || (rc = MsiViewExecute(view, 0)) != ERROR_SUCCESS) {
            FailWin32(L"Could not read the InstalloManagedAction table", rc);
        }
        pinned::Scheduler scheduler(h, database);
        PMSIHANDLE row;
        while ((rc = MsiViewFetch(view, &row)) == ERROR_SUCCESS) {
            const std::wstring action = internal::FetchString(row, 1);
            Record record = scheduler.NewRecord(scheduler.Removing() ? L"remove" : L"install");
            record.Set(L"Entry", internal::FetchString(row, 3));
            scheduler.Add(record, L"Data", internal::FetchString(row, 4));
            record.Set(L"Payload", ToBase64(ReadBinaryStream(h, internal::FetchString(row, 2))));
            rc = MsiSetPropertyW(h, action.c_str(), EncodeData({record}).c_str());
            if (rc != ERROR_SUCCESS) {
                FailWin32(L"Could not pass the .NET custom action " + action + L" to the install script", rc);
            }
        }
        if (rc != ERROR_NO_MORE_ITEMS) {
            FailWin32(L"Could not read the InstalloManagedAction table", rc);
        }
        scheduler.Finish();
        return ERROR_SUCCESS;
    } catch (const Error& e) {
        ReportError(h, e.message);
        return ERROR_INSTALL_FAILURE;
    }
}

UINT RunDeferred(MSIHANDLE h) {
    try {
        const std::vector<Record> records = ParseData(GetProperty(h, L"CustomActionData"));
        if (records.size() != 1) {
            Fail(L"The .NET custom action has no data. Is the InstalloManagedSchedule action in the sequence?");
        }
        // As LocalSystem, a repair or removal uses the property values saved at first install, never those of the current command line.
        const Record record = pinned::Resolve(records[0], pinned::RunsAsSystem());
        int flags = 1;
        flags |= MsiGetMode(h, MSIRUNMODE_ROLLBACK) ? 2 : 0;
        flags |= MsiGetMode(h, MSIRUNMODE_COMMIT) ? 4 : 0;
        return Run(h, L"deferred", FromBase64(record.Require(L"Payload")), record.Require(L"Entry"),
                   pinned::EncodePairs(pinned::GetPieces(record, L"Data")), flags);
    } catch (const Error& e) {
        ReportError(h, e.message);
        return ERROR_INSTALL_FAILURE;
    }
}

}  // namespace installo::managed
