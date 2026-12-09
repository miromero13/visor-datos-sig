import type { CacheGrafo } from "@/Application/Services/alertaGrafo";

/**
 * Cache of the current road graph file keyed by its sha256 (Mesa de escenarios). IndexedDB database `alerta-crucena`,
 * store `grafos`; only the latest graph is kept (each save clears the store first). Failures (private mode, quota,
 * no IndexedDB) make the cache a no-op: the graph is downloaded again.
 */
const DB = "alerta-crucena";
const STORE = "grafos";

function pedir<T>(request: IDBRequest<T>): Promise<T> {
  return new Promise((resolve, reject) => {
    request.onsuccess = () => resolve(request.result);
    request.onerror = () => reject(request.error);
  });
}

function abrir(idb: IDBFactory): Promise<IDBDatabase> {
  const request = idb.open(DB, 1);
  request.onupgradeneeded = () => {
    if (!request.result.objectStoreNames.contains(STORE)) request.result.createObjectStore(STORE, { keyPath: "sha256" });
  };
  return pedir(request);
}

export function cacheIndexedDb(idb: IDBFactory): CacheGrafo {
  return {
    async leer(sha256) {
      const db = await abrir(idb);
      try {
        const registro = (await pedir(db.transaction(STORE, "readonly").objectStore(STORE).get(sha256))) as { bytes: ArrayBuffer } | undefined;
        return registro ? new Uint8Array(registro.bytes) : null;
      } finally {
        db.close();
      }
    },
    async guardar(sha256, bytes) {
      const db = await abrir(idb);
      try {
        const tx = db.transaction(STORE, "readwrite");
        const store = tx.objectStore(STORE);
        store.clear();
        store.put({ sha256, bytes: bytes.slice().buffer, guardadoEn: new Date().toISOString() });
        await new Promise<void>((resolve, reject) => {
          tx.oncomplete = () => resolve();
          tx.onerror = () => reject(tx.error);
          tx.onabort = () => reject(tx.error);
        });
      } finally {
        db.close();
      }
    },
  };
}

export function cacheEnMemoria(): CacheGrafo {
  let actual: { sha256: string; bytes: Uint8Array } | null = null;
  return {
    async leer(sha256) { return actual?.sha256 === sha256 ? actual.bytes : null; },
    async guardar(sha256, bytes) { actual = { sha256, bytes }; },
  };
}

/** IndexedDB when the browser has it; otherwise a cache that only lives while the page is open. */
export function crearCacheGrafo(): CacheGrafo {
  return typeof indexedDB !== "undefined" ? cacheIndexedDb(indexedDB) : cacheEnMemoria();
}
