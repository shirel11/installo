// XML file edits through MSXML6 (XPath).
// Table InstalloXmlEdit: XmlEdit, Component_, File, XPath, Value, Namespaces ("prefix=uri;prefix2=uri2"), Action:
//   set     every node the XPath selects (element, attribute, text) gets its text set to Value; the XPath must select at least one node (default).
//   ensure  when the XPath selects nothing, the path is created and gets Value; otherwise nothing changes. The XPath must be a simple absolute path:
//           /step/step[@attr='value']/... with an optional last step @attr (prefixes from Namespaces are allowed).
//   add     Value is one XML element, appended to every element the XPath selects, unless an equal child element is already there.
//   remove  every node the XPath selects is removed (elements and attributes); nothing happens when there is none.
// The document is loaded with whitespace preserved and re-saved by MSXML, so layout is kept but attribute quoting may be normalised. New
// elements get the indentation of their siblings.
// The file is opened once through a verified handle (see VerifiedFile): no links, one hard link, a folder that Users cannot write to. Its bytes
// are loaded into MSXML from a memory stream and the result is written back through the same handle.
// Uninstall (only when the file is still there, for example a permanent file, and not while a major upgrade replaces the product): an element
// that add inserted is removed again (not one that was already there), and what ensure created (remembered in the protected product key) is removed. set and remove are not undone.
// Journal: the original bytes are saved to <token>.<idx>.bak before the file is changed; rollback writes them back through a verified handle.
#include "common.h"

#include <msxml6.h>
#include <objidl.h>
#include <wrl/client.h>

#include <cwctype>
#include <functional>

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

struct Namespace {
    std::wstring prefix;
    std::wstring uri;
};

std::vector<Namespace> ParseNamespaces(const std::wstring& text) {
    std::vector<Namespace> result;
    for (const std::wstring& raw : Split(text, L';')) {
        const std::wstring item = Trim(raw);
        const size_t eq = item.find(L'=');
        if (!item.empty() && eq != std::wstring::npos && eq > 0) {
            result.push_back({Trim(item.substr(0, eq)), Trim(item.substr(eq + 1))});
        }
    }

    return result;
}

ComPtr<IXMLDOMDocument2> NewDocument(const std::wstring& namespaces) {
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

    return document;
}

void LoadBytes(IXMLDOMDocument2* document, const std::string& bytes) {
    ComPtr<IStream> source = MemoryStream(bytes);
    VARIANT sourceVariant;
    VariantInit(&sourceVariant);
    sourceVariant.vt = VT_UNKNOWN;
    sourceVariant.punkVal = source.Get();
    VARIANT_BOOL loaded = VARIANT_FALSE;
    const HRESULT hr = document->load(sourceVariant, &loaded);
    if (FAILED(hr) || loaded == VARIANT_FALSE) {
        Fail(L"The XML could not be parsed (" + ParseErrorText(document) + L").");
    }
}

std::string SaveBytes(IXMLDOMDocument2* document) {
    ComPtr<IStream> target = MemoryStream(std::string());
    VARIANT targetVariant;
    VariantInit(&targetVariant);
    targetVariant.vt = VT_UNKNOWN;
    targetVariant.punkVal = target.Get();
    const HRESULT hr = document->save(targetVariant);
    if (FAILED(hr)) {
        FailHr(L"Could not save the XML", hr);
    }

    return StreamBytes(target.Get());
}

std::vector<ComPtr<IXMLDOMNode>> Select(IXMLDOMNode* context, const std::wstring& xpath) {
    ComPtr<IXMLDOMNodeList> nodes;
    const HRESULT hr = context->selectNodes(Bstr(xpath), &nodes);
    if (FAILED(hr) || nodes == nullptr) {
        FailHr(L"The XPath expression '" + xpath + L"' is not valid", FAILED(hr) ? hr : E_FAIL);
    }

    std::vector<ComPtr<IXMLDOMNode>> result;
    LONG count = 0;
    nodes->get_length(&count);
    for (LONG i = 0; i < count; ++i) {
        ComPtr<IXMLDOMNode> node;
        if (FAILED(nodes->get_item(i, &node)) || node == nullptr) {
            Fail(L"Could not read a node selected by '" + xpath + L"'.");
        }

        result.push_back(node);
    }

    return result;
}

DOMNodeType TypeOf(IXMLDOMNode* node) {
    DOMNodeType type = NODE_INVALID;
    node->get_nodeType(&type);
    return type;
}

std::wstring XmlOf(IXMLDOMNode* node) {
    BSTR text = nullptr;
    node->get_xml(&text);
    return TakeBstr(text);
}

bool IsWhitespaceText(IXMLDOMNode* node) {
    if (node == nullptr || TypeOf(node) != NODE_TEXT) {
        return false;
    }

    const std::wstring text = XmlOf(node);
    return text.find_first_not_of(L" \t\r\n") == std::wstring::npos;
}

// Removes a node; for an element also the white space text in front of it, so no empty line is left.
void RemoveNode(IXMLDOMNode* node) {
    if (TypeOf(node) == NODE_ATTRIBUTE) {
        ComPtr<IXMLDOMNode> owner;
        ComPtr<IXMLDOMElement> element;
        if (FAILED(node->selectSingleNode(Bstr(L".."), &owner)) || owner == nullptr || FAILED(owner.As(&element))) {
            Fail(L"Could not find the element of an attribute to remove.");
        }

        ComPtr<IXMLDOMAttribute> attribute;
        ComPtr<IXMLDOMAttribute> removed;
        if (FAILED(node->QueryInterface(IID_PPV_ARGS(&attribute))) || FAILED(element->removeAttributeNode(attribute.Get(), &removed))) {
            Fail(L"Could not remove an attribute.");
        }

        return;
    }

    ComPtr<IXMLDOMNode> parent;
    if (FAILED(node->get_parentNode(&parent)) || parent == nullptr) {
        Fail(L"Could not remove a node without a parent (the document element cannot be removed).");
    }

    ComPtr<IXMLDOMNode> previous;
    ComPtr<IXMLDOMNode> removed;
    if (SUCCEEDED(node->get_previousSibling(&previous)) && IsWhitespaceText(previous.Get())) {
        parent->removeChild(previous.Get(), &removed);
    }

    if (FAILED(parent->removeChild(node, &removed))) {
        Fail(L"Could not remove a node.");
    }
}

// Appends child to parent with the indentation of the other children (or one level deeper than the parent).
void AppendIndented(IXMLDOMDocument2* document, IXMLDOMNode* parent, IXMLDOMNode* child) {
    ComPtr<IXMLDOMNode> first;
    ComPtr<IXMLDOMNode> last;
    parent->get_firstChild(&first);
    parent->get_lastChild(&last);
    std::wstring indent;
    std::wstring closing;
    for (ComPtr<IXMLDOMNode> node = first; node != nullptr;) {
        ComPtr<IXMLDOMNode> next;
        if (TypeOf(node.Get()) == NODE_ELEMENT) {
            ComPtr<IXMLDOMNode> before;
            if (SUCCEEDED(node->get_previousSibling(&before)) && IsWhitespaceText(before.Get())) {
                indent = XmlOf(before.Get());
            }

            break;
        }

        node->get_nextSibling(&next);
        node = next;
    }

    ComPtr<IXMLDOMNode> parentBefore;
    if (indent.empty() && SUCCEEDED(parent->get_previousSibling(&parentBefore)) && IsWhitespaceText(parentBefore.Get())) {
        closing = XmlOf(parentBefore.Get());  // the parent's own indentation
        indent = closing + L"  ";
    }

    ComPtr<IXMLDOMNode> added;
    VARIANT where;
    VariantInit(&where);
    if (!indent.empty()) {
        ComPtr<IXMLDOMText> space;
        document->createTextNode(Bstr(indent), &space);
        if (last != nullptr && IsWhitespaceText(last.Get())) {
            where.vt = VT_UNKNOWN;
            where.punkVal = last.Get();
            parent->insertBefore(space.Get(), where, &added);
            if (FAILED(parent->insertBefore(child, where, &added))) {
                Fail(L"Could not add an element.");
            }

            return;
        }

        parent->appendChild(space.Get(), &added);
        if (FAILED(parent->appendChild(child, &added))) {
            Fail(L"Could not add an element.");
        }

        if (!closing.empty()) {
            ComPtr<IXMLDOMText> tail;
            document->createTextNode(Bstr(closing), &tail);
            parent->appendChild(tail.Get(), &added);
        }

        return;
    }

    if (FAILED(parent->appendChild(child, &added))) {
        Fail(L"Could not add an element.");
    }
}

// The element of the add value: exactly one element, namespace prefixes declared from Namespaces.
ComPtr<IXMLDOMNode> ParseFragment(const std::wstring& value, const std::wstring& namespaces) {
    ComPtr<IXMLDOMDocument2> holder = NewDocument(L"");
    std::wstring declarations;
    for (const Namespace& ns : ParseNamespaces(namespaces)) {
        declarations += L" xmlns:" + ns.prefix + L"='" + ns.uri + L"'";
    }

    LoadBytes(holder.Get(), ToUtf8(L"<installo-fragment" + declarations + L">" + value + L"</installo-fragment>"));
    ComPtr<IXMLDOMElement> root;
    holder->get_documentElement(&root);
    ComPtr<IXMLDOMNode> element;
    int elements = 0;
    for (const ComPtr<IXMLDOMNode>& node : Select(root.Get(), L"node()")) {
        const DOMNodeType type = TypeOf(node.Get());
        if (type == NODE_ELEMENT) {
            element = node;
            ++elements;
        } else if (!(type == NODE_TEXT && IsWhitespaceText(node.Get())) && type != NODE_COMMENT) {
            elements = 2;
        }
    }

    if (elements != 1) {
        Fail(L"The value of an add edit must be exactly one XML element, for example <add key=\"Mode\" value=\"fast\" />.");
    }

    return element;
}

// Children of parent that equal the element (same serialised XML).
std::vector<ComPtr<IXMLDOMNode>> EqualChildren(IXMLDOMNode* parent, IXMLDOMNode* element) {
    std::vector<ComPtr<IXMLDOMNode>> result;
    const std::wstring wanted = XmlOf(element);
    for (const ComPtr<IXMLDOMNode>& child : Select(parent, L"*")) {
        if (XmlOf(child.Get()) == wanted) {
            result.push_back(child);
        }
    }

    return result;
}

struct Step {
    std::wstring text;    // the step as written, used to rebuild the XPath of a prefix
    std::wstring name;    // qualified name (prefix:local or local)
    bool attribute = false;
    std::vector<std::pair<std::wstring, std::wstring>> predicates;  // [@name='value']
};

// "/a/p:b[@k='v'][@k2=\"v2\"]/@attr" into steps; fails when the path is not of that simple form.
std::vector<Step> ParseSimplePath(const std::wstring& xpath) {
    const std::wstring usage = L"An ensure edit needs a simple absolute XPath such as /configuration/appSettings/add[@key='Mode']/@value, not '" + xpath + L"'.";
    auto isNameChar = [](wchar_t c) { return iswalnum(c) || c == L'_' || c == L'-' || c == L'.' || c == L':'; };
    if (xpath.size() < 2 || xpath[0] != L'/' || xpath[1] == L'/') {
        Fail(usage);
    }

    std::vector<Step> steps;
    size_t i = 0;
    while (i < xpath.size()) {
        if (xpath[i] != L'/') {
            Fail(usage);
        }

        const size_t stepStart = ++i;
        Step step;
        if (i < xpath.size() && xpath[i] == L'@') {
            step.attribute = true;
            ++i;
        }

        const size_t nameStart = i;
        while (i < xpath.size() && isNameChar(xpath[i])) {
            ++i;
        }

        step.name = xpath.substr(nameStart, i - nameStart);
        if (step.name.empty() || step.name.front() == L':' || step.name.back() == L':' || (step.attribute && !steps.empty() && steps.back().attribute)) {
            Fail(usage);
        }

        while (!step.attribute && i < xpath.size() && xpath[i] == L'[') {
            if (i + 1 >= xpath.size() || xpath[i + 1] != L'@') {
                Fail(usage);
            }

            i += 2;
            const size_t keyStart = i;
            while (i < xpath.size() && isNameChar(xpath[i])) {
                ++i;
            }

            const std::wstring key = xpath.substr(keyStart, i - keyStart);
            if (key.empty() || i + 1 >= xpath.size() || xpath[i] != L'=' || (xpath[i + 1] != L'\'' && xpath[i + 1] != L'"')) {
                Fail(usage);
            }

            const wchar_t quote = xpath[i + 1];
            const size_t close = xpath.find(quote, i + 2);
            if (close == std::wstring::npos || close + 1 >= xpath.size() || xpath[close + 1] != L']') {
                Fail(usage);
            }

            step.predicates.emplace_back(key, xpath.substr(i + 2, close - i - 2));
            i = close + 2;
        }

        step.text = xpath.substr(stepStart, i - stepStart);
        if (!steps.empty() && steps.back().attribute) {
            Fail(usage);  // nothing may follow an attribute
        }

        steps.push_back(step);
    }

    return steps;
}

std::wstring UriOf(const std::wstring& qualified, const std::vector<Namespace>& namespaces) {
    const size_t colon = qualified.find(L':');
    if (colon == std::wstring::npos) {
        return L"";
    }

    const std::wstring prefix = qualified.substr(0, colon);
    for (const Namespace& ns : namespaces) {
        if (ns.prefix == prefix) {
            return ns.uri;
        }
    }

    Fail(L"The XPath prefix '" + prefix + L"' is not declared in the namespaces of the edit.");
}

// Sets a (possibly prefixed) attribute on an element.
void SetAttribute(IXMLDOMDocument2* document, IXMLDOMNode* element, const std::wstring& qualified, const std::wstring& value,
                  const std::vector<Namespace>& namespaces) {
    const std::wstring uri = UriOf(qualified, namespaces);
    ComPtr<IXMLDOMNode> attribute;
    VARIANT type;
    VariantInit(&type);
    type.vt = VT_I4;
    type.lVal = NODE_ATTRIBUTE;
    if (FAILED(document->createNode(type, Bstr(qualified), Bstr(uri), &attribute)) || attribute == nullptr) {
        Fail(L"Could not create the attribute '" + qualified + L"'.");
    }

    attribute->put_text(Bstr(value));
    ComPtr<IXMLDOMNamedNodeMap> attributes;
    ComPtr<IXMLDOMNode> replaced;
    if (FAILED(element->get_attributes(&attributes)) || attributes == nullptr || FAILED(attributes->setNamedItem(attribute.Get(), &replaced))) {
        Fail(L"Could not set the attribute '" + qualified + L"'.");
    }
}

// Creates what is missing of a simple path and gives the last node the value.
void CreatePath(IXMLDOMDocument2* document, const std::wstring& xpath, const std::wstring& value, const std::wstring& namespaces) {
    const std::vector<Step> steps = ParseSimplePath(xpath);
    const std::vector<Namespace> declared = ParseNamespaces(namespaces);
    ComPtr<IXMLDOMNode> current;
    size_t existing = 0;
    for (size_t count = steps.size() - 1; count > 0 && current == nullptr; --count) {
        std::wstring prefix;
        for (size_t i = 0; i < count; ++i) {
            prefix += L"/" + steps[i].text;
        }

        const std::vector<ComPtr<IXMLDOMNode>> found = Select(document, prefix);
        if (!found.empty()) {
            current = found.front();
            existing = count;
        }
    }

    if (current == nullptr) {
        Fail(L"The ensure edit '" + xpath + L"' cannot be created: the document element is not '" + steps.front().name + L"'.");
    }

    for (size_t i = existing; i < steps.size(); ++i) {
        const Step& step = steps[i];
        if (step.attribute) {
            SetAttribute(document, current.Get(), step.name, value, declared);
            return;
        }

        ComPtr<IXMLDOMNode> element;
        VARIANT type;
        VariantInit(&type);
        type.vt = VT_I4;
        type.lVal = NODE_ELEMENT;
        const std::wstring uri = UriOf(step.name, declared);
        const size_t colon = step.name.find(L':');
        // A prefixed step names an element of that namespace: create it without the prefix, so it takes the namespace as its own.
        const std::wstring local = colon == std::wstring::npos ? step.name : step.name.substr(colon + 1);
        if (FAILED(document->createNode(type, Bstr(local), Bstr(uri), &element)) || element == nullptr) {
            Fail(L"Could not create the element '" + step.name + L"'.");
        }

        for (const auto& predicate : step.predicates) {
            SetAttribute(document, element.Get(), predicate.first, predicate.second, declared);
        }

        AppendIndented(document, current.Get(), element.Get());
        current = element;
    }

    current->put_text(Bstr(value));
}

constexpr const wchar_t* kCreatedKey = L"ConfigEdits";

void Apply(MSIHANDLE h, const Record& r) {
    const std::wstring file = r.Require(L"File");
    const std::wstring xpath = r.Require(L"XPath");
    const std::wstring action = r.Get(L"Action").empty() ? L"Set" : r.Get(L"Action");
    const std::wstring id = r.Require(L"XmlEdit");
    ComScope com;
    if (r.Get(L"Op") == L"remove") {
        std::wstring created;
        // Only what this product put there: an item that was in the file before is left alone.
        const bool undo = (EqualsIgnoreCase(action, L"Add") || EqualsIgnoreCase(action, L"Ensure")) &&
                          propstore::ReadValue(r.Require(L"ProductCode"), kCreatedKey, id, created);
        if (!undo || r.Get(L"Phase") == L"upgrade" || GetFileAttributesW(file.c_str()) == INVALID_FILE_ATTRIBUTES) {
            return;
        }

        EditFileWith(file, journal::PathFor(r, L"bak"), true, [&](const std::string& input, std::string& output) {
            return UndoBytes(input, action, xpath, r.Get(L"Value"), r.Get(L"Namespaces"), output);
        });
        LogInfo(h, L"XML edit undone in '" + file + L"'");
        return;
    }

    bool created = false;
    EditFileWith(file, journal::PathFor(r, L"bak"), true, [&](const std::string& input, std::string& output) {
        return EditXml(input, action, xpath, r.Get(L"Value"), r.Get(L"Namespaces"), output, &created);
    });
    if (created) {
        propstore::WriteValue(r.Require(L"ProductCode"), kCreatedKey, id, L"created");
    }

    LogInfo(h, L"XML edit (" + action + L") in '" + file + L"'");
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
    return EditXml(input, L"Set", xpath, value, namespaces, output, nullptr);
}

int EditXml(const std::string& input, const std::wstring& action, const std::wstring& xpath, const std::wstring& value, const std::wstring& namespaces,
            std::string& output, bool* created) {
    if (created != nullptr) {
        *created = false;
    }

    ComPtr<IXMLDOMDocument2> document = NewDocument(namespaces);
    LoadBytes(document.Get(), input);
    const std::vector<ComPtr<IXMLDOMNode>> nodes = Select(document.Get(), xpath);
    int changed = 0;
    if (EqualsIgnoreCase(action, L"Set")) {
        if (nodes.empty()) {
            Fail(L"The XPath expression '" + xpath + L"' matched no node.");
        }

        for (const ComPtr<IXMLDOMNode>& node : nodes) {
            const HRESULT hr = node->put_text(Bstr(value));
            if (FAILED(hr)) {
                FailHr(L"Could not set the value of a node selected by '" + xpath + L"'", hr);
            }
        }

        changed = static_cast<int>(nodes.size());
    } else if (EqualsIgnoreCase(action, L"Ensure")) {
        ParseSimplePath(xpath);  // the path must be creatable even when it exists now
        if (nodes.empty()) {
            CreatePath(document.Get(), xpath, value, namespaces);
            changed = 1;
            if (created != nullptr) {
                *created = true;
            }
        }
    } else if (EqualsIgnoreCase(action, L"Add")) {
        const ComPtr<IXMLDOMNode> fragment = ParseFragment(value, namespaces);
        if (nodes.empty()) {
            Fail(L"The XPath expression '" + xpath + L"' of an add edit matched no element to add to.");
        }

        for (const ComPtr<IXMLDOMNode>& parent : nodes) {
            if (TypeOf(parent.Get()) != NODE_ELEMENT) {
                Fail(L"The XPath expression '" + xpath + L"' of an add edit must select elements.");
            }

            if (EqualChildren(parent.Get(), fragment.Get()).empty()) {
                ComPtr<IXMLDOMNode> copy;
                fragment->cloneNode(VARIANT_TRUE, &copy);
                AppendIndented(document.Get(), parent.Get(), copy.Get());
                ++changed;
                if (created != nullptr) {
                    *created = true;
                }
            }
        }
    } else if (EqualsIgnoreCase(action, L"Remove")) {
        for (const ComPtr<IXMLDOMNode>& node : nodes) {
            RemoveNode(node.Get());
        }

        changed = static_cast<int>(nodes.size());
    } else {
        Fail(L"Unknown XML edit action '" + action + L"' (use set, ensure, add or remove).");
    }

    output = changed == 0 ? input : SaveBytes(document.Get());
    return changed;
}

int UndoBytes(const std::string& input, const std::wstring& action, const std::wstring& xpath, const std::wstring& value, const std::wstring& namespaces,
              std::string& output) {
    ComPtr<IXMLDOMDocument2> document = NewDocument(namespaces);
    LoadBytes(document.Get(), input);
    int changed = 0;
    if (EqualsIgnoreCase(action, L"Add")) {
        const ComPtr<IXMLDOMNode> fragment = ParseFragment(value, namespaces);
        for (const ComPtr<IXMLDOMNode>& parent : Select(document.Get(), xpath)) {
            for (const ComPtr<IXMLDOMNode>& child : EqualChildren(parent.Get(), fragment.Get())) {
                RemoveNode(child.Get());
                ++changed;
            }
        }
    } else if (EqualsIgnoreCase(action, L"Ensure")) {
        for (const ComPtr<IXMLDOMNode>& node : Select(document.Get(), xpath)) {
            RemoveNode(node.Get());
            ++changed;
        }
    }

    output = changed == 0 ? input : SaveBytes(document.Get());
    return changed;
}

void EditFile(const std::wstring& file, const std::wstring& xpath, const std::wstring& value, const std::wstring& namespaces,
              const std::wstring& backup, bool requireProtectedFolder) {
    ComScope com;
    EditFileWith(file, backup, requireProtectedFolder,
                 [&](const std::string& input, std::string& output) { return EditBytes(input, xpath, value, namespaces, output); });
}

void EditFileWith(const std::wstring& file, const std::wstring& backup, bool requireProtectedFolder,
                  const std::function<int(const std::string&, std::string&)>& edit) {
    // One handle for check, backup, read and write: the file cannot be swapped for a link in between.
    const VerifiedFile target = VerifiedFile::Open(file, requireProtectedFolder);
    const std::string bytes = target.ReadAll();
    WriteAllBytes(backup, bytes);
    std::string output;
    try {
        if (edit(bytes, output) == 0) {
            return;  // nothing changed: the file is left as it is
        }
    } catch (const Error& e) {
        Fail(L"'" + file + L"': " + e.message);
    }

    target.Replace(output);
}

UINT Schedule(MSIHANDLE h) {
    const ScheduleSpec spec{
        L"XmlEdit", L"InstalloXmlEdit", {L"XmlEdit", L"Component_", L"File", L"XPath", L"Value", L"Namespaces", L"Action"},
        L"InstalloXmlEditExec", L"InstalloXmlEditRollback", false, false, true};
    return RunSchedule(h, spec);
}

UINT Execute(MSIHANDLE h) { return RunExecute(h, L"XmlEdit", Apply); }
UINT Rollback(MSIHANDLE h) { return RunRollback(h, L"XmlEdit", Undo); }

}  // namespace xmledit
}  // namespace installo
