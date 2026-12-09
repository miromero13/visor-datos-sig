import { Fragment, type ReactNode } from "react";
import { Link } from "react-router-dom";
import privacidad from "@/Presentation/Legal/aviso-de-privacidad.md?raw";
import condiciones from "@/Presentation/Legal/condiciones-de-uso.md?raw";
import { parseMarkdown, type Inline } from "@/Presentation/Legal/markdown";

const documentos = { privacidad, condiciones };

const inline = (content: Inline[]): ReactNode =>
  content.map((part, index) => {
    if (part.kind === "strong") return <strong key={index}>{part.text}</strong>;
    if (part.kind === "code") return <code key={index} className="rounded bg-slate-100 px-1 text-[0.9em]">{part.text}</code>;
    if (part.kind === "link") return <a key={index} href={part.href} target="_blank" rel="noopener noreferrer" className="text-blue-700 underline">{part.text}</a>;
    return <Fragment key={index}>{part.text}</Fragment>;
  });

/**
 * Privacy notice and terms of Alerta Cruceña (`/privacidad`, `/condiciones`). They render the team drafts of
 * `docs/fair/legal` (copied to `src/Presentation/Legal`, kept identical by a test): unreviewed, as the drafts say.
 */
export function LegalPage({ documento }: { documento: keyof typeof documentos }) {
  const blocks = parseMarkdown(documentos[documento]);
  return (
    <main className="min-h-[100dvh] bg-white px-5 py-10 text-slate-800">
      <article className="mx-auto grid max-w-[720px] gap-4 text-[15px] leading-7">
        <Link to="/" className="text-sm font-medium text-blue-700">← Volver al mapa de Alerta Cruceña</Link>
        <p role="note" className="rounded-lg border border-amber-300 bg-amber-50 p-3 text-sm text-amber-900">
          Borrador sin revisión legal. Puede cambiar antes de la publicación definitiva.
        </p>
        {blocks.map((block, index) => {
          if (block.kind === "heading") {
            if (block.level === 1) return <h1 key={index} className="text-3xl font-semibold tracking-tight text-slate-950">{inline(block.content)}</h1>;
            if (block.level === 2) return <h2 key={index} className="mt-4 text-xl font-semibold text-slate-950">{inline(block.content)}</h2>;
            return <h3 key={index} className="mt-2 text-base font-semibold text-slate-950">{inline(block.content)}</h3>;
          }
          if (block.kind === "quote") return <blockquote key={index} className="border-l-4 border-slate-300 pl-4 text-slate-600">{inline(block.content)}</blockquote>;
          if (block.kind === "list") return <ul key={index} className="grid list-disc gap-1 pl-6">{block.items.map((item, itemIndex) => <li key={itemIndex}>{inline(item)}</li>)}</ul>;
          if (block.kind === "table")
            return (
              <div key={index} className="overflow-x-auto">
                <table className="w-full border-collapse text-sm">
                  <thead><tr>{block.header.map((cell, cellIndex) => <th key={cellIndex} className="border-b border-slate-300 p-2 text-left">{inline(cell)}</th>)}</tr></thead>
                  <tbody>{block.rows.map((row, rowIndex) => <tr key={rowIndex}>{row.map((cell, cellIndex) => <td key={cellIndex} className="border-b border-slate-100 p-2 align-top">{inline(cell)}</td>)}</tr>)}</tbody>
                </table>
              </div>
            );
          return <p key={index}>{inline(block.content)}</p>;
        })}
      </article>
    </main>
  );
}
