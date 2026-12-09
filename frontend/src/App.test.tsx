import { render, screen, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { MemoryRouter } from 'react-router-dom'
import { App } from './App'
// @ts-expect-error Node built-ins are available in Vitest's Node environment.
import { readFileSync } from 'node:fs'
declare const process: { cwd(): string }
function renderAt(path: string) {
  return render(
    <MemoryRouter initialEntries={[path]}>
      <App />
    </MemoryRouter>,
  )
}


describe('VisorDatosSIG routes', () => {
  it('presents project scope, the stack in use, academic context, and contributors on the landing page at /sig', () => {
    renderAt('/sig')

    expect(screen.getByRole('heading', { name: /información geográfica, vista con contexto/i })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: /conocer el proyecto/i })).toHaveAttribute('data-slot', 'button')
    expect(screen.getByText(/VisorDatosSIG es una plataforma web/i)).toBeInTheDocument()
    expect(screen.getAllByText(/SQL Server 2022/i).length).toBeGreaterThan(0)
    expect(screen.getAllByText(/MapLibre/i).length).toBeGreaterThan(0)
    expect(screen.getByText(/Universidad Autónoma Gabriel René Moreno/i)).toBeInTheDocument()
    expect(screen.getByText('FICCT', { exact: true })).toBeInTheDocument()
    expect(screen.getByText('Sistemas de Información Geográfica', { exact: true })).toBeInTheDocument()
    expect(screen.getByText(/Ing\. Perez Ferreira Ubaldo/i)).toBeInTheDocument()
    expect(screen.getByText('Ingeniería en Sistemas', { exact: true })).toBeInTheDocument()
    expect(screen.getByText(/Luis Gabriel Janco/i)).toBeInTheDocument()
    expect(screen.getByText(/María Ilse Romero/i)).toBeInTheDocument()
    // T34 (S11): the landing states what exists today, verified against the repository; nothing "previsto" or invented.
    expect(screen.getByRole('heading', { name: 'Tecnologías en uso' })).toBeInTheDocument()
    expect(screen.getByText('ASP.NET Core 10 Web API')).toBeInTheDocument()
    expect(screen.getByText('Microsoft.Data.SqlClient')).toBeInTheDocument()
    expect(document.body.textContent).not.toMatch(/previst|pendientes de implementación|planificado|futura|Entity Framework|Visual Studio/i)
    expect(within(screen.getByRole('navigation')).getByRole('link', { name: /acceder/i })).toHaveAttribute('href', '/login')
  })

  it('shows an enabled public login form', async () => {
    renderAt('/login')

    // AuthProvider first verifies the session ("Verificando sesión…") before showing the form.
    expect(await screen.findByRole('heading', { name: /ingresá a tu espacio/i })).toBeInTheDocument()
    expect(screen.getByLabelText(/usuario/i)).toBeEnabled()
    expect(screen.getByLabelText(/usuario/i)).toHaveAttribute('data-slot', 'input')
    expect(screen.getByTestId('login-panel')).toHaveAttribute('data-slot', 'card')
    expect(screen.getByLabelText('Contraseña')).toBeEnabled()
    expect(screen.getByRole('checkbox', { name: /mantener sesión iniciada/i })).toBeEnabled()
    expect(screen.getByRole('button', { name: /ingresar/i })).toBeEnabled()
    expect(screen.getByRole('button', { name: /ingresar/i })).toHaveAttribute('data-slot', 'button')
  })

  it('keeps every TSX source to one React component declaration', () => {
    const files = import.meta.glob('./**/*.tsx', { eager: true, query: '?raw', import: 'default' }) as Record<string, string>
    for (const [file, source] of Object.entries(files)) {
      const componentFunctions = [...source.matchAll(/\bfunction\s+[A-Z]\w*\s*\(/g)]
      expect(componentFunctions.length, file).toBeLessThanOrEqual(1)
    }
  })

  it('layers MapLibre below Tailwind utilities so absolute map hosts retain their height', () => {
    expect(readFileSync(`${process.cwd()}/src/styles.css`, 'utf8').trim()).toBe(
      '@import "tailwindcss";\n@import "maplibre-gl/dist/maplibre-gl.css" layer(base);',
    )
  })

  it('does not reintroduce unlayered MapLibre styles from page imports', () => {
    const files = import.meta.glob('./**/*.tsx', { eager: true, query: '?raw', import: 'default' }) as Record<string, string>
    const unlayered = Object.entries(files)
      .filter(([, source]) => /^import\s+["']maplibre-gl\/dist\/maplibre-gl\.css["']/m.test(source))
      .map(([file]) => file)
    expect(unlayered).toEqual([])
  })
})
