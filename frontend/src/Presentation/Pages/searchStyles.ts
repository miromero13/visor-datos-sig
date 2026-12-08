/** Tailwind classes shared by the search-style pages (Consultas, Usuarios); replaces the old global CSS. */
export const searchStyles = {
  page: "box-border flex h-[calc(100vh-56px)] min-w-0 flex-col overflow-hidden px-3 py-[18px] md:px-6",
  heading: "mb-3.5 shrink-0",
  panel:
    "flex min-h-0 flex-1 flex-col rounded-[14px] border border-slate-200 bg-white p-4 shadow-[0_4px_20px_-2px_rgba(15,23,42,0.05)] min-[521px]:px-[22px] min-[521px]:py-[18px] [&_h2]:m-0 [&_h2]:mb-3.5 [&_h2]:shrink-0 [&_h2]:text-[15px] [&_h2]:font-semibold [&_h2]:tracking-[-0.01em] [&_h2]:text-slate-900",
  controls:
    "grid shrink-0 grid-cols-1 items-end gap-x-4 gap-y-3 min-[521px]:grid-cols-2 min-[901px]:grid-cols-[minmax(190px,0.9fr)_minmax(240px,1.6fr)_repeat(2,minmax(160px,1fr))] [&_label]:flex [&_label]:min-w-0 [&_label]:flex-col [&_label]:gap-1.5 [&_label]:text-xs [&_label]:font-semibold [&_label]:text-slate-600 [&_input]:box-border [&_input]:h-10 [&_input]:w-full [&_input]:min-w-0 [&_input]:rounded-lg [&_input]:border [&_input]:border-slate-200 [&_input]:bg-white [&_input]:px-3 [&_input]:text-[13px] [&_input]:font-normal [&_input]:text-slate-900 [&_input]:transition [&_input:hover]:border-slate-300 [&_input:focus-visible]:border-blue-600 [&_input:focus-visible]:outline-none [&_input:focus-visible]:ring-3 [&_input:focus-visible]:ring-blue-600/15 [&_input::placeholder]:text-slate-400",
  query: "min-w-0",
  alert: "mb-3.5 rounded-lg border border-red-200 bg-red-50 px-3.5 py-2.5 text-[13px] text-red-800",
  tableWrap: "min-h-0 flex-1 overflow-auto rounded-lg border border-slate-200 bg-white",
  table:
    "w-full border-separate border-spacing-0 text-left text-[13px] [&_td]:overflow-hidden [&_td]:text-ellipsis [&_td]:whitespace-nowrap [&_td]:border-b [&_td]:border-slate-100 [&_td]:px-3.5 [&_td]:py-2.5 [&_th]:sticky [&_th]:top-0 [&_th]:z-10 [&_th]:overflow-hidden [&_th]:text-ellipsis [&_th]:whitespace-nowrap [&_th]:border-b [&_th]:border-slate-200 [&_th]:bg-slate-50 [&_th]:px-3.5 [&_th]:py-2.5 [&_th]:text-[11px] [&_th]:font-semibold [&_th]:uppercase [&_th]:tracking-[0.05em] [&_th]:text-slate-600 [&_.col-shrink]:w-[1%] [&_.col-id]:w-[90px] [&_.col-actions]:w-[1%] [&_.col-actions]:text-right [&_tbody_tr]:cursor-pointer [&_tbody_tr]:transition-colors [&_tbody_tr:hover]:bg-slate-50 [&_tbody_tr.selected]:bg-blue-50 [&_tbody_tr.selected:hover]:bg-blue-100 [&_tbody_tr:last-child_td]:border-b-0",
  mapLink:
    "inline-flex cursor-pointer items-center justify-center gap-1.5 whitespace-nowrap rounded-md border border-slate-200 bg-slate-50 px-2 py-1 text-[11px] font-semibold text-blue-600 transition hover:border-blue-200 hover:bg-blue-50 hover:text-blue-700 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-blue-600/20",
};
