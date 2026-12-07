import { Link } from '@tanstack/react-router'
import { Clock, Mail, MapPin, Phone } from 'lucide-react'
import type { ReactNode } from 'react'

import logo from '@/assets/logo-coatzacoalcos.webp'

// Datos de contacto ficticios: prototipo académico.
export function PiePagina() {
  return (
    <footer className="mt-auto border-t-4 border-progress bg-footer-surface text-table-header-foreground">
      <div className="mx-auto grid w-full max-w-[1800px] gap-10 px-5 py-12 sm:px-8 md:grid-cols-2 lg:grid-cols-[1.4fr_1fr_1fr_1.2fr] lg:px-12 2xl:px-16">
        <div className="flex flex-col gap-4">
          <img src={logo} alt="H. Ayuntamiento de Coatzacoalcos" className="h-10 w-fit" />
          <p className="font-serif text-sh1 font-normal">Catastro Municipal de Coatzacoalcos</p>
          <p className="max-w-sm text-sd opacity-90">
            Dirección de Catastro. Las reglas de valuación y vigencia siguen la Ley de Catastro del Estado de Veracruz.
          </p>
        </div>
        <Columna titulo="Trámites">
          <Enlace href="/">Cédula catastral</Enlace>
          <Enlace href="/">Constancia de no adeudo</Enlace>
          <Enlace href="/verificar">Verificar un documento</Enlace>
          <li>
            <Link to="/mis-predios" search={{}} className="text-b1 underline-offset-4 hover:underline">
              Consultar mi predio
            </Link>
          </li>
        </Columna>
        <Columna titulo="Información">
          <Enlace href="/ayuda">Preguntas frecuentes</Enlace>
          <Enlace href="/privacidad">Aviso de privacidad</Enlace>
          <Enlace href="/terminos">Términos de uso</Enlace>
          <Enlace href="/accesibilidad">Accesibilidad</Enlace>
        </Columna>
        <Columna titulo="Atención">
          <Dato icono={<MapPin />}>
            <div className="flex flex-col gap-0.5">
              <span>Palacio Municipal, planta baja. Centro, Coatzacoalcos, Ver.</span>
              <a
                href="https://maps.google.com/?q=Palacio+Municipal+de+Coatzacoalcos,+Av.+Ignacio+Zaragoza+404,+Centro,+Coatzacoalcos,+Veracruz"
                target="_blank"
                rel="noopener noreferrer"
                className="text-sd underline opacity-85 hover:opacity-100"
              >
                Abrir en Google Maps
              </a>
            </div>
          </Dato>
          <li className="my-1 overflow-hidden rounded-md border border-table-header-foreground/20 shadow-sm">
            <iframe
              title="Ubicación de la Dirección de Catastro - Palacio Municipal de Coatzacoalcos"
              src="https://maps.google.com/maps?q=Palacio+Municipal+de+Coatzacoalcos,+Av.+Ignacio+Zaragoza+404,+Centro,+Coatzacoalcos,+Veracruz&t=&z=16&ie=UTF8&iwloc=&output=embed"
              className="h-28 w-full border-0"
              loading="lazy"
              referrerPolicy="no-referrer-when-downgrade"
            />
          </li>
          <Dato icono={<Clock />}>Lunes a viernes de 8:00 a 15:00 h</Dato>
          <Dato icono={<Phone />}>921 000 0000, ext. 1200</Dato>
          <Dato icono={<Mail />}>catastro@pakofx.online</Dato>
        </Columna>
      </div>
      <div className="border-t border-table-header-foreground/25">
        <div className="mx-auto flex w-full max-w-[1800px] flex-col gap-2 px-5 py-4 text-sd sm:px-8 md:flex-row md:items-center md:justify-between lg:px-12 2xl:px-16">
          <p className="opacity-90">© {new Date().getFullYear()} H. Ayuntamiento de Coatzacoalcos</p>
          <p className="font-semibold tracking-wide">PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL</p>
        </div>
      </div>
    </footer>
  )
}

function Columna({ titulo, children }: { titulo: string; children: ReactNode }) {
  return (
    <div className="flex flex-col gap-3">
      <h2 className="text-sd font-bold uppercase tracking-wider opacity-80">{titulo}</h2>
      <ul className="flex flex-col gap-2">{children}</ul>
    </div>
  )
}

function Enlace({ href, children }: { href: string; children: ReactNode }) {
  return (
    <li>
      <a href={href} className="text-b1 underline-offset-4 hover:underline">
        {children}
      </a>
    </li>
  )
}

function Dato({ icono, children }: { icono: ReactNode; children: ReactNode }) {
  return (
    <li className="flex gap-3 text-sd [&>svg]:mt-0.5 [&>svg]:size-4 [&>svg]:shrink-0">
      {icono}
      <span className="opacity-95">{children}</span>
    </li>
  )
}
