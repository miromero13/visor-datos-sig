/**
 * The small Markdown subset of the legal drafts (`docs/fair/legal`): headings, paragraphs, lists, block quotes and
 * tables, with **bold**, `code` and [links](https://…). Parsed into data and rendered as React elements, never as HTML.
 */
export type Inline = { kind: "text" | "strong" | "code"; text: string } | { kind: "link"; text: string; href: string };
export type Block =
  | { kind: "heading"; level: 1 | 2 | 3; content: Inline[] }
  | { kind: "paragraph"; content: Inline[] }
  | { kind: "quote"; content: Inline[] }
  | { kind: "list"; items: Inline[][] }
  | { kind: "table"; header: Inline[][]; rows: Inline[][][] };

export function parseInline(text: string): Inline[] {
  const result: Inline[] = [];
  const pattern = /\*\*(.+?)\*\*|`([^`]+)`|\[([^\]]+)\]\((https?:\/\/[^)\s]+)\)/g;
  let last = 0;
  for (const match of text.matchAll(pattern)) {
    if (match.index! > last) result.push({ kind: "text", text: text.slice(last, match.index) });
    if (match[1] !== undefined) result.push({ kind: "strong", text: match[1] });
    else if (match[2] !== undefined) result.push({ kind: "code", text: match[2] });
    else result.push({ kind: "link", text: match[3], href: match[4] });
    last = match.index! + match[0].length;
  }
  if (last < text.length) result.push({ kind: "text", text: text.slice(last) });
  return result;
}

const cells = (line: string) => line.trim().replace(/^\||\|$/g, "").split("|").map((cell) => parseInline(cell.trim()));

export function parseMarkdown(source: string): Block[] {
  const blocks: Block[] = [];
  const lines = source.replace(/\r\n/g, "\n").split("\n");
  let i = 0;
  while (i < lines.length) {
    const line = lines[i];
    if (!line.trim()) { i++; continue; }
    const heading = /^(#{1,3})\s+(.*)$/.exec(line);
    if (heading) {
      blocks.push({ kind: "heading", level: heading[1].length as 1 | 2 | 3, content: parseInline(heading[2].trim()) });
      i++;
      continue;
    }
    if (line.startsWith(">")) {
      const parts: string[] = [];
      while (i < lines.length && lines[i].startsWith(">")) parts.push(lines[i++].replace(/^>\s?/, ""));
      blocks.push({ kind: "quote", content: parseInline(parts.join(" ").trim()) });
      continue;
    }
    if (line.trim().startsWith("|")) {
      const rows: string[] = [];
      while (i < lines.length && lines[i].trim().startsWith("|")) rows.push(lines[i++]);
      const body = rows.slice(1).filter((row) => !/^\s*\|?\s*:?-{2,}/.test(row));
      blocks.push({ kind: "table", header: cells(rows[0]), rows: body.map(cells) });
      continue;
    }
    if (/^\s*([-*]|\d+\.)\s+/.test(line)) {
      const items: string[] = [];
      while (i < lines.length && lines[i].trim()) {
        if (/^\s*([-*]|\d+\.)\s+/.test(lines[i])) items.push(lines[i].replace(/^\s*([-*]|\d+\.)\s+/, ""));
        else items[items.length - 1] += " " + lines[i].trim();
        i++;
      }
      blocks.push({ kind: "list", items: items.map((item) => parseInline(item.trim())) });
      continue;
    }
    const parts: string[] = [];
    while (i < lines.length && lines[i].trim() && !/^(#{1,3}\s|>|\s*\||\s*([-*]|\d+\.)\s)/.test(lines[i])) parts.push(lines[i++].trim());
    blocks.push({ kind: "paragraph", content: parseInline(parts.join(" ")) });
  }
  return blocks;
}
