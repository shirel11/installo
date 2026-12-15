// Pure rule of the firewall port field: a port (8080), a range (5000-5010), a comma list (80,443), or a [PROPERTY].

const PROPERTY = /^\[[A-Za-z_][A-Za-z0-9_.]*\]$/;

const validPort = (s: string): boolean => /^\d{1,5}$/.test(s) && Number(s) >= 1 && Number(s) <= 65535;

/** True when one item (a port, a range or a property) is allowed. */
function validItem(item: string): boolean {
  if (PROPERTY.test(item)) return true;
  const range = /^(\d{1,5})\s*-\s*(\d{1,5})$/.exec(item);
  if (range) return validPort(range[1]!) && validPort(range[2]!) && Number(range[1]) <= Number(range[2]);
  return validPort(item);
}

/** True for an empty text (no port) or a port expression the firewall accepts. */
export function isValidPortList(value: string): boolean {
  const v = value.trim();
  if (v === "") return true;
  return v.split(",").every((item) => validItem(item.trim()));
}
