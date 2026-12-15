import { describe, expect, it } from "vitest";
import { decodeReg, parseReg } from "../../src/screens/system/regImport";

const SAMPLE = [
  "Windows Registry Editor Version 5.00",
  "",
  "; a comment",
  "[HKEY_LOCAL_MACHINE\\SOFTWARE\\Acme\\Agent]",
  '@="default text"',
  '"Name"="C:\\\\Program Files\\\\Acme \\"x\\""',
  '"Count"=dword:0000002a',
  '"Big"=hex(b):ff,ff,ff,ff,00,00,00,00',
  '"Bin"=hex:de,ad,be,ef',
  '"Path"=hex(2):25,00,50,00,41,00,54,00,48,00,25,00,00,00',
  '"Multi"=hex(7):61,00,00,00,62,00,00,00,00,00',
  '"Gone"=-',
  "",
  "[-HKEY_CURRENT_USER\\Software\\Old]",
  "[HKEY_CURRENT_USER\\Software\\Empty]",
  "[HKEY_CLASSES_ROOT\\.acme]",
  '@="Acme.File"',
].join("\r\n");

describe(".reg import", () => {
  it("reads strings, numbers, binary, expandable and multi strings, and the default value", () => {
    const { entries, skipped } = parseReg(SAMPLE);
    const key = "SOFTWARE\\Acme\\Agent";
    expect(entries).toEqual([
      { root: "HKLM", key, value: "default text" },
      { root: "HKLM", key, name: "Name", value: 'C:\\Program Files\\Acme "x"' },
      { root: "HKLM", key, name: "Count", value: 42, type: "dword" },
      { root: "HKLM", key, name: "Big", value: 4294967295, type: "qword" },
      { root: "HKLM", key, name: "Bin", value: "deadbeef", type: "binary" },
      { root: "HKLM", key, name: "Path", value: "%PATH%", type: "expandString" },
      { root: "HKLM", key, name: "Multi", value: "a\nb", type: "multiString" },
      { root: "HKCR", key: ".acme", value: "Acme.File" },
    ]);
    // "Gone"=- , the deleted key, and the key without a value.
    expect(skipped).toBe(3);
  });

  it("joins hex values that continue on the next line", () => {
    const { entries } = parseReg('[HKEY_CURRENT_USER\\Software\\A]\n"Bin"=hex:01,02,\\\n  03,04\n');
    expect(entries).toEqual([{ root: "HKCU", key: "Software\\A", name: "Bin", value: "01020304", type: "binary" }]);
  });

  it("skips values outside a key and unknown hives", () => {
    const r = parseReg('"Orphan"="x"\n[HKEY_FOO\\Bar]\n"A"="1"\n');
    expect(r.entries).toEqual([]);
    expect(r.skipped).toBeGreaterThanOrEqual(2);
  });

  it("decodes UTF-16 with a byte order mark and plain UTF-8", () => {
    const text = '[HKEY_CURRENT_USER\\Software\\A]\n"N"="\u05E9"\n';
    const utf16 = new Uint8Array(2 + text.length * 2);
    utf16.set([0xff, 0xfe]);
    for (let i = 0; i < text.length; i++) {
      utf16[2 + i * 2] = text.charCodeAt(i) & 0xff;
      utf16[3 + i * 2] = text.charCodeAt(i) >> 8;
    }
    expect(decodeReg(utf16.buffer)).toBe(text);
    expect(decodeReg(new TextEncoder().encode(text).buffer as ArrayBuffer)).toBe(text);
    expect(parseReg(decodeReg(utf16.buffer)).entries[0]?.value).toBe("\u05E9");
  });
});
