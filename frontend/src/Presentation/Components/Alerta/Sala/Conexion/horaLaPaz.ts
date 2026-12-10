/** Clock time in Santa Cruz (America/La_Paz, UTC−4, no daylight saving), 24 h: «16:45» or «16:45:07». */

const formatos = {
  minutos: new Intl.DateTimeFormat("es-BO", { timeZone: "America/La_Paz", hour: "2-digit", minute: "2-digit", hourCycle: "h23" }),
  segundos: new Intl.DateTimeFormat("es-BO", { timeZone: "America/La_Paz", hour: "2-digit", minute: "2-digit", second: "2-digit", hourCycle: "h23" }),
};

export function horaLaPaz(fecha: Date, conSegundos = false): string {
  const partes = (conSegundos ? formatos.segundos : formatos.minutos).formatToParts(fecha);
  const valor = (tipo: Intl.DateTimeFormatPartTypes) => partes.find((p) => p.type === tipo)?.value ?? "00";
  const hora = `${valor("hour")}:${valor("minute")}`;
  return conSegundos ? `${hora}:${valor("second")}` : hora;
}
