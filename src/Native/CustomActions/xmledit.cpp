// XML file value set through MSXML6 (XPath).
// Table InstalloXmlEdit: XmlEdit, Component_, File, XPath, Value, Namespaces ("prefix=uri;prefix2=uri2").
// Every node the XPath selects (element, attribute, text) gets its text set to Value. The XPath must select at least one node.
// The document is loaded with whitespace preserved and re-saved by MSXML, so layout is kept but attribute quoting may be normalised.
// The file is opened once through a verified handle (see VerifiedFile): no links, one hard link, a folder that Users cannot write to. Its bytes
// are loaded into MSXML from a memory stream and the result is written back through the same handle.
// Journal: the original bytes are saved to <token>.<idx>.bak before the file is changed; rollback writes them back through a verified handle.
#include "common.h"

#include <msxml6.h>
#include <objidl.h>
#include <wrl/client.h>

#include "com.h"

#pragma comment(lib, "msxml6.lib")

namespace installo {
namespace xmledit {

namespace {

using Microsoft::WRL::ComPtr;

std::wstring ParseErrorText(IXMLDOMDocument2* document) {
    ComPtr<IXMLDOMParseError> error;
    if (SUCCEEDED(document->get_parseError(&error)) && error != nullptr) {
        BSTR reason = nullptr;
        LONG line = 0;
        error->get_reason(&reason);
        error->get_line(&line);
        return L"line " + std::to_wstring(line) + L": " + Trim(TakeBstr(reason));
    }

    return L"unknown parse error";
}

// "a=uri1;b=uri2" becomes "xmlns:a='uri1' xmlns:b='uri2'".
std::wstring BuildNamespaces(const std::wstring& text) {
    std::wstring result;
    for (const std::wstring& raw : Split(text, L';')) {
        const std::wstring item = Trim(raw);
        if (item.empty()) {
            continue;
        }

        const size_t eq = item.find(L'=');
        if (eq == std::wstring::npos || eq == 0) {
            Fail(L"Invalid namespace declaration '" + item + L"', expected prefix=uri.");
        }

        if (!result.empty()) {
            result += L" ";
        }

        result += L"xmlns:" + Trim(item.substr(0, eq)) + L"='" + Trim(item.substr(eq + 1)) + L"'";
    }

    return result;
}

void SetBoolProperty(IXMLDOMDocument2* document, const wchar_t* name, bool value) {
    VARIANT v;
    VariantInit(&v);
    v.vt = VT_BOOL;
    v.boolVal = value ? VARIANT_TRUE : VARIANT_FALSE;
    const HRESULT hr = document->setProperty(Bstr(name), v);
    if (FAILED(hr)) {
        FailHr(std::wstring(L"Could not set the XML parser option ") + name, hr);
    }
}

ComPtr<IStream> MemoryStream(const std::string& bytes) {
    ComPtr<IStream> stream;
    HRESULT hr = CreateStreamOnHGlobal(nullptr, TRUE, &stream);
    if (FAILED(hr)) {
        FailHr(L"Could not create a memory stream", hr);
    }

    ULONG written = 0;
    if (!bytes.empty()) {
        hr = stream->Write(bytes.data(), static_cast<ULONG>(bytes.size()), &written);
        if (FAILED(hr) || written != bytes.size()) {
            FailHr(L"Could not fill a memory stream", FAILED(hr) ? hr : E_FAIL);
        }
    }

    LARGE_INTEGER zero{};
    stream->Seek(zero, STREAM_SEEK_SET, nullptr);
    return stream;
}

std::string StreamBytes(IStream* stream) {
    STATSTG stat{};
    HRESULT hr = stream->Stat(&stat, STATFLAG_NONAME);
    if (FAILED(hr)) {
        FailHr(L"Could not read the saved XML", hr);
    }

    std::string bytes(static_cast<size_t>(stat.cbSize.QuadPart), '\0');
    LARGE_INTEGER zero{};
    stream->Seek(zero, STREAM_SEEK_SET, nullptr);
    ULONG read = 0;
    if (!bytes.empty()) {
        hr = stream->Read(bytes.data(), static_cast<ULONG>(bytes.size()), &read);
        if (FAILED(hr)) {
            FailHr(L"Could not read the saved XML", hr);
        }
    }

    bytes.resize(read);
    return bytes;
}

void Apply(MSIHANDLE h, const Record& r) {
    const std::wstring file = r.Require(L"File");
    const std::wstring xpath = r.Require(L"XPath");
    if (r.Get(L"Op") != L"install") {
        return;
    }

    EditFile(file, xpath, r.Get(L"Value"), r.Get(L"Namespaces"), journal::PathFor(r, L"bak"), true);
    LogInfo(h, L"XML value set in '" + file + L"'");
}

void Undo(MSIHANDLE h, const Record& r) {
    const std::wstring backup = journal::PathFor(r, L"bak");
    std::string original;
    if (!journal::Read(backup, original)) {
        return;
    }

    // Restore through a verified handle: the target must pass the same checks as for the edit.
    const std::wstring file = r.Require(L"File");
    VerifiedFile::Open(file, true).Replace(original);
    LogInfo(h, L"rollback: restored '" + file + L"'");
}

}  // namespace

int EditBytes(const std::string& input, const std::wstring& xpath, const std::wstring& value, const std::wstring& namespaces, std::string& output) {
    ComPtr<IXMLDOMDocument2> document;
    HRESULT hr = CoCreateInstance(__uuidof(DOMDocument60), nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&document));
    if (FAILED(hr)) {
        FailHr(L"MSXML 6.0 is not available", hr);
    }

    document->put_async(VARIANT_FALSE);
    document->put_validateOnParse(VARIANT_FALSE);
    document->put_resolveExternals(VARIANT_FALSE);
    document->put_preserveWhiteSpace(VARIANT_TRUE);
    // Hardening: no DTD, no document() function, no script in XSLT, bounded nesting.
    SetBoolProperty(document.Get(), L"ProhibitDTD", true);
    SetBoolProperty(document.Get(), L"AllowDocumentFunction", false);
    SetBoolProperty(document.Get(), L"AllowXsltScript", false);
    {
        VARIANT depth;
        VariantInit(&depth);
        depth.vt = VT_I4;
        depth.lVal = 256;
        hr = document->setProperty(Bstr(L"MaxElementDepth"), depth);
        if (FAILED(hr)) {
            FailHr(L"Could not set the XML parser option MaxElementDepth", hr);
        }

        Variant language;
        language.SetString(L"XPath");
        document->setProperty(Bstr(L"SelectionLanguage"), language.get());
        const std::wstring declarations = BuildNamespaces(namespaces);
        if (!declarations.empty()) {
            Variant ns;
            ns.SetString(declarations);
            document->setProperty(Bstr(L"SelectionNamespaces"), ns.get());
        }
    }

    ComPtr<IStream> source = MemoryStream(input);
    VARIANT sourceVariant;
    VariantInit(&sourceVariant);
    sourceVariant.vt = VT_UNKNOWN;
    sourceVariant.punkVal = source.Get();
    VARIANT_BOOL loaded = VARIANT_FALSE;
    hr = document->load(sourceVariant, &loaded);
    if (FAILED(hr) || loaded == VARIANT_FALSE) {
        Fail(L"The XML could not be parsed (" + ParseErrorText(document.Get()) + L").");
    }

    ComPtr<IXMLDOMNodeList> nodes;
    hr = document->selectNodes(Bstr(xpath), &nodes);
    if (FAILED(hr) || nodes == nullptr) {
        FailHr(L"The XPath expression '" + xpath + L"' is not valid", hr);
    }

    LONG count = 0;
    nodes->get_length(&count);
    if (count == 0) {
        Fail(L"The XPath expression '" + xpath + L"' matched no node.");
    }

    for (LONG i = 0; i < count; ++i) {
        ComPtr<IXMLDOMNode> node;
        if (FAILED(nodes->get_item(i, &node)) || node == nullptr) {
            Fail(L"Could not read a node selected by '" + xpath + L"'.");
        }

        hr = node->put_text(Bstr(value));
        if (FAILED(hr)) {
            FailHr(L"Could not set the value of a node selected by '" + xpath + L"'", hr);
        }
    }

    ComPtr<IStream> target = MemoryStream(std::string());
    VARIANT targetVariant;
    VariantInit(&targetVariant);
    targetVariant.vt = VT_UNKNOWN;
    targetVariant.punkVal = target.Get();
    hr = document->save(targetVariant);
    if (FAILED(hr)) {
        FailHr(L"Could not save the XML", hr);
    }

    output = StreamBytes(target.Get());
    return static_cast<int>(count);
}

void EditFile(const std::wstring& file, const std::wstring& xpath, const std::wstring& value, const std::wstring& namespaces,
              const std::wstring& backup, bool requireProtectedFolder) {
    ComScope com;
    // One handle for check, backup, read and write: the file cannot be swapped for a link in between.
    const VerifiedFile target = VerifiedFile::Open(file, requireProtectedFolder);
    const std::string bytes = target.ReadAll();
    WriteAllBytes(backup, bytes);
    std::string output;
    try {
        EditBytes(bytes, xpath, value, namespaces, output);
    } catch (const Error& e) {
        Fail(L"'" + file + L"': " + e.message);
    }

    target.Replace(output);
}

UINT Schedule(MSIHANDLE h) {
    const ScheduleSpec spec{
        L"XmlEdit", L"InstalloXmlEdit", {L"XmlEdit", L"Component_", L"File", L"XPath", L"Value", L"Namespaces"},
        L"InstalloXmlEditExec", L"InstalloXmlEditRollback", true};
    return RunSchedule(h, spec);
}

UINT Execute(MSIHANDLE h) { return RunExecute(h, L"XmlEdit", Apply); }
UINT Rollback(MSIHANDLE h) { return RunRollback(h, L"XmlEdit", Undo); }

}  // namespace xmledit
}  // namespace installo
