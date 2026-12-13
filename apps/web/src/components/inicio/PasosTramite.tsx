import { Download, House, Upload, UserRound, type LucideIcon } from 'lucide-react'

const PASOS: { icono: LucideIcon; titulo: string; texto: string }[] = [
  { icono: UserRound, titulo: 'Crea tu cuenta', texto: 'Confirma tu correo. Después abre «Mi identidad» y sube los documentos que te pidan.' },
  { icono: House, titulo: 'Vincula tu predio', texto: 'Cuando validen tu identidad, abre «Mis predios». Ten a mano el último recibo del predial.' },
  { icono: Upload, titulo: 'Sube tus documentos', texto: 'Consulta los requisitos y sigue la revisión en Mis trámites.' },
  { icono: Download, titulo: 'Paga y descarga', texto: 'Elige tarjeta, transferencia o efectivo. Cuando tu documento esté listo, descárgalo en Mis trámites.' },
]

export function PasosTramite() {
  return (
    <section className="flex flex-col gap-6" aria-labelledby="asi-funciona">
      <h2 id="asi-funciona" className="font-serif text-h1 font-normal">
        Así funciona
      </h2>
      <ol className="grid gap-6 sm:grid-cols-2 lg:grid-cols-4">
        {PASOS.map(({ icono: Icono, titulo, texto }, i) => (
          <li key={titulo} className="flex flex-col gap-3 border-t-4 border-progress pt-4">
            <span className="flex items-center gap-2 text-sd font-bold text-primary">
              <Icono className="size-6" aria-hidden />
              Paso {i + 1}
            </span>
            <h3 className="text-sh1">{titulo}</h3>
            <p className="text-muted-foreground">{texto}</p>
          </li>
        ))}
      </ol>
    </section>
  )
}
