import logo from '@/assets/logo-coatzacoalcos.webp'

export function App() {
  return (
    <div className="flex min-h-dvh flex-col bg-background text-foreground">
      <header className="border-b-4 border-progress bg-primary px-4 py-3">
        <img src={logo} alt="H. Ayuntamiento de Coatzacoalcos" className="h-10 w-auto" />
      </header>
      <main className="mx-auto w-full max-w-5xl flex-1 px-4 py-10">
        <h1 className="font-serif text-h1 text-primary">Catastro Municipal</h1>
        <p className="mt-2 text-b1 text-muted-foreground">Esqueleto de la aplicación web.</p>
      </main>
      <footer className="bg-primary px-4 py-2 text-center text-sd font-semibold text-primary-foreground">
        PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL
      </footer>
    </div>
  )
}
