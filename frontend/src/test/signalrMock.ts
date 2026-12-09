import { vi } from "vitest";

/** Recording stand-in for @microsoft/signalr: tests push hub events with `hub.emit`. */
export class FakeHubConnection {
  handlers = new Map<string, (payload: unknown) => void>();
  reconnecting?: () => void;
  reconnected?: () => void;
  closed?: (error?: Error) => void;
  start = vi.fn(async () => { if (signalr.failStarts > 0) { signalr.failStarts--; throw new Error("401"); } });
  stop = vi.fn(async () => {});
  on(name: string, handler: (payload: unknown) => void) { this.handlers.set(name, handler); }
  onreconnecting(handler: () => void) { this.reconnecting = handler; }
  onreconnected(handler: () => void) { this.reconnected = handler; }
  onclose(handler: (error?: Error) => void) { this.closed = handler; }
  emit(name: string, payload: unknown) { this.handlers.get(name)?.(payload); }
}

export const signalr = { connections: [] as FakeHubConnection[], urls: [] as Array<{ url: string; options: unknown }>, failStarts: 0 };

export function resetSignalr() {
  signalr.connections = [];
  signalr.urls = [];
  signalr.failStarts = 0;
}

export const signalrMock = {
  HubConnectionBuilder: class {
    withUrl(url: string, options: unknown) { signalr.urls.push({ url, options }); return this; }
    withAutomaticReconnect() { return this; }
    configureLogging() { return this; }
    build() { const connection = new FakeHubConnection(); signalr.connections.push(connection); return connection; }
  },
  LogLevel: { Warning: 3 },
};
