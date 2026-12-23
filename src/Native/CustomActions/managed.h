// .NET custom actions (managed.cpp): unpack, start the managed host, serve the session over a private pipe.
#pragma once

#include "common.h"

#include <functional>
#include <utility>

namespace installo::managed {

// Packed assembly folder (see ManagedActionPayload.cs).
struct Payload {
    std::wstring assembly;                                      // file name of the user assembly
    std::vector<std::pair<std::wstring, std::string>> files;    // relative path ('\' separators) and content
};

// One outgoing frame: op byte, then fields (i32 little endian; strings as i32 byte length + UTF-8).
class FrameWriter {
public:
    explicit FrameWriter(uint8_t op) : bytes_(1, static_cast<char>(op)) {}
    void Int(int32_t value);
    void Text(const std::wstring& value);
    const std::string& Bytes() const { return bytes_; }

private:
    std::string bytes_;
};

// Reads the fields of one incoming frame. Fails with a readable message on a truncated frame.
class FrameReader {
public:
    explicit FrameReader(const std::string& bytes) : bytes_(bytes) {}
    uint8_t Op() const { return bytes_.empty() ? 0 : static_cast<uint8_t>(bytes_[0]); }
    int32_t Int();
    std::wstring Text();

private:
    const std::string& bytes_;
    size_t at_ = 1;
};

// Answers one host request: fills reply (already an OK frame) and returns ERROR_SUCCESS, or returns a Win32 error code.
using RequestHandler = std::function<UINT(FrameReader& request, FrameWriter& reply)>;
using LogSink = std::function<void(const std::wstring& message)>;

// Pure helpers, exposed for the self test.
bool IsSafeRelativePath(const std::wstring& path);
Payload ParsePayload(const std::string& bytes);
std::wstring ToBase64(const std::string& bytes);
std::string FromBase64(const std::wstring& text);

// How long an action may run without calling the session before it counts as hung.
constexpr DWORD kIdleTimeoutMs = 60 * 60 * 1000;

// Unpacks, starts "dotnet Installo.ManagedActions.dll <pipe>", serves requests until the host reports its result, cleans up. Returns the
// action's result code. flags: 1 deferred, 2 rollback, 4 commit. Fails (Error) when the host cannot run or
// makes no request for idleTimeoutMs (the time the installer itself needs to answer, such as a message box, does not count).
UINT RunHost(const Payload& payload, const std::wstring& entry, const std::wstring& data, int flags, const RequestHandler& handle, const LogSink& log,
             DWORD idleTimeoutMs = kIdleTimeoutMs);

// Entry points.
UINT RunImmediate(MSIHANDLE h, const wchar_t* exportName);
// Entry point Installo_ManagedNN: runs the immediate action registered for that export name.
template <int N>
UINT Immediate(MSIHANDLE h) {
    static_assert(N >= 1 && N <= 99);
    const wchar_t name[] = {L'I', L'n', L's', L't', L'a', L'l', L'l', L'o', L'_', L'M', L'a', L'n', L'a', L'g', L'e', L'd',
                            static_cast<wchar_t>(L'0' + N / 10), static_cast<wchar_t>(L'0' + N % 10), 0};
    return RunImmediate(h, name);
}
UINT Schedule(MSIHANDLE h);
UINT RunDeferred(MSIHANDLE h);

}  // namespace installo::managed
