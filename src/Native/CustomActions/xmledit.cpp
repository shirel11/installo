// XML file value set through MSXML6 (XPath).
// Table InstalloXmlEdit: XmlEdit, Component_, File, XPath, Value, Namespaces ("prefix=uri;prefix2=uri2").
// Every node the XPath selects (element, attribute, text) gets its text set to Value. The XPath must select at least one node.
// The document is loaded with whitespace preserved and re-saved by MSXML, so layout is kept but attribute quoting may be normalised.
// Journal: the original file is copied to <idx>.bak before it is changed; rollback copies it back.
#include "common.h"

#include <msxml6.h>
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

void Apply(MSIHANDLE h, const Record& r) {
    const std::wstring file = r.Require(L"File");
    const std::wstring xpath = r.Require(L"XPath");
    const std::wstring value = r.Get(L"Value");
    if (r.Get(L"Op") != L"install") {
        return;
    }

    ComScope com;
    ComPtr<IXMLDOMDocument2> document;
    HRESULT hr = CoCreateInstance(__uuidof(DOMDocument60), nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&document));
    if (FAILED(hr)) {
        FailHr(L"MSXML 6.0 is not available", hr);
    }

    document->put_async(VARIANT_FALSE);
    document->put_validateOnParse(VARIANT_FALSE);
    document->put_resolveExternals(VARIANT_FALSE);
    document->put_preserveWhiteSpace(VARIANT_TRUE);
    {
        Variant language;
        language.SetString(L"XPath");
        document->setProperty(Bstr(L"SelectionLanguage"), language.get());
        const std::wstring namespaces = BuildNamespaces(r.Get(L"Namespaces"));
        if (!namespaces.empty()) {
            Variant ns;
            ns.SetString(namespaces);
            document->setProperty(Bstr(L"SelectionNamespaces"), ns.get());
        }
    }

    if (GetFileAttributesW(file.c_str()) == INVALID_FILE_ATTRIBUTES) {
        FailWin32(L"The XML file '" + file + L"' does not exist", GetLastError());
    }

    // Back up before the first change so rollback can restore the file byte for byte.
    const std::wstring backup = journal::PathFor(r, L"bak");
    if (CopyFileW(file.c_str(), backup.c_str(), FALSE) == FALSE) {
        FailWin32(L"Could not back up '" + file + L"'", GetLastError());
    }

    Variant source;
    source.SetString(file);
    VARIANT_BOOL loaded = VARIANT_FALSE;
    hr = document->load(source.get(), &loaded);
    if (FAILED(hr) || loaded == VARIANT_FALSE) {
        Fail(L"The XML file '" + file + L"' could not be parsed (" + ParseErrorText(document.Get()) + L").");
    }

    ComPtr<IXMLDOMNodeList> nodes;
    hr = document->selectNodes(Bstr(xpath), &nodes);
    if (FAILED(hr) || nodes == nullptr) {
        FailHr(L"The XPath expression '" + xpath + L"' is not valid", hr);
    }

    LONG count = 0;
    nodes->get_length(&count);
    if (count == 0) {
        Fail(L"The XPath expression '" + xpath + L"' matched no node in '" + file + L"'.");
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

    Variant target;
    target.SetString(file);
    hr = document->save(target.get());
    if (FAILED(hr)) {
        FailHr(L"Could not save the XML file '" + file + L"'", hr);
    }

    LogInfo(h, L"XML value set in '" + file + L"' (" + std::to_wstring(count) + L" node(s))");
}

void Undo(MSIHANDLE h, const Record& r) {
    const std::wstring backup = journal::PathFor(r, L"bak");
    if (!journal::Exists(backup)) {
        return;
    }

    const std::wstring file = r.Require(L"File");
    if (CopyFileW(backup.c_str(), file.c_str(), FALSE) == FALSE) {
        FailWin32(L"Could not restore '" + file + L"' from its backup", GetLastError());
    }

    LogInfo(h, L"rollback: restored '" + file + L"'");
}

}  // namespace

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
