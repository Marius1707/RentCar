/// <reference types="vite/client" />

interface ImportMetaEnv {
  /** Backend base URL when the frontend is not served through the Vite proxy (empty in development). */
  readonly VITE_API_URL?: string
}

interface ImportMeta {
  readonly env: ImportMetaEnv
}
