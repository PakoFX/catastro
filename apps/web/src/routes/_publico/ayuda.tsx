import { Link, createFileRoute } from '@tanstack/react-router'
import {
  ChevronDown,
  Clock,
  CreditCard,
  FileCheck,
  FileText,
  HelpCircle,
  Landmark,
  Lock,
  Mail,
  MapPin,
  Phone,
  QrCode,
  Search,
  Sparkles,
} from 'lucide-react'
import { Children, isValidElement, useId, useMemo, useState, type ReactNode } from 'react'

import escollera from '@/assets/banner-ayuda-escollera.webp'
import { BannerMunicipal } from '@/components/marco/BannerMunicipal'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { FICHAS_SERVICIOS, requisitoRepresentacionPredioAjeno } from '@/lib/fichas-servicios'

export const Route = createFileRoute('/_publico/ayuda')({
  head: () => ({ meta: [{ title: 'Preguntas Frecuentes · Catastro Coatzacoalcos' }] }),
  component: PaginaAyuda,
})

interface Pregunta {
  id: string
  categoria: 'tramites' | 'pagos' | 'validacion' | 'cuentas' | 'atencion'
  pregunta: string
  respuesta: string | React.ReactNode
  destacada?: boolean
}

const PREGUNTAS: Pregunta[] = [
  // Trámites Catastrales
  {
    id: 'que-es-cedula',
    categoria: 'tramites',
    pregunta: '¿Qué es la cédula catastral y para qué sirve?',
    destacada: true,
    respuesta: (
      <div className="space-y-2">
        <p>
          La cédula catastral es el documento oficial expedido por la Dirección de Catastro Municipal que identifica de forma única a un bien inmueble dentro de la circunscripción territorial de Coatzacoalcos.
        </p>
        <p>
          En ella se certifican los datos físicos, jurídicos y económicos del predio: su <strong>clave catastral oficial de 22 dígitos</strong>, nombre del propietario o poseedor, superficie de terreno y construcción, medidas, linderos y colindancias, así como su valor catastral vigente. Es indispensable para trámites de escrituración notarial, contratos de compraventa, hipotecas, donaciones y regularizaciones.
        </p>
      </div>
    ),
  },
  {
    id: 'vigencia-cedula',
    categoria: 'tramites',
    pregunta: '¿Cuál es la vigencia de la cédula y la constancia de no adeudo?',
    destacada: true,
    respuesta: (
      <p>
        La cédula catastral tiene una vigencia de <strong>{FICHAS_SERVICIOS.cedula.vigencia}</strong> y la
        constancia de no adeudo de <strong>{FICHAS_SERVICIOS.no_adeudo.vigencia}</strong>. La emisión de un
        documento nuevo sustituye al anterior.
      </p>
    ),
  },
  {
    id: 'requisitos-cedula',
    categoria: 'tramites',
    pregunta: '¿Cuáles son los requisitos para solicitar la cédula catastral?',
    respuesta: (
      <div className="space-y-2">
        <p>Para personas físicas se requiere:</p>
        <ul className="list-disc pl-5 space-y-1">
          <li>Copia de escritura o título de propiedad debidamente inscrito en el Registro Público.</li>
          <li>Recibo del impuesto predial al corriente (sin adeudos).</li>
          <li>Identificación oficial con fotografía (INE o pasaporte vigente).</li>
          <li>CURP o RFC del titular.</li>
          <li>Plano o croquis con medidas y colindancias de las construcciones existentes.</li>
          <li>Fotografías impresas de las fachadas y exteriores del predio (a color y con fecha).</li>
          <li>{requisitoRepresentacionPredioAjeno}</li>
        </ul>
        <p className="text-sd text-muted-foreground mt-2">
          Para personas morales se adiciona el Acta Constitutiva y el poder notarial del representante legal.
        </p>
      </div>
    ),
  },
  {
    id: 'certificado-valor',
    categoria: 'tramites',
    pregunta: '¿Qué es el Certificado de Valor Catastral y cómo se solicita?',
    respuesta: (
      <div className="space-y-2">
        <p>
          Es la constancia oficial que acredita el avalúo catastral del inmueble conforme a las tablas de valores unitarios de suelo y construcción aprobadas por el Congreso del Estado.
        </p>
        <p>
          Para traslados de dominio o trámites notariales, se debe presentar en seis tantos el formato <strong>DC-016</strong> firmado y sellado por Notario Público (mismo que puede solicitarse vía correo electrónico a{' '}
          <a href="mailto:certificado.valor@coatzacoalcos.gob.mx" className="text-primary underline">
            certificado.valor@coatzacoalcos.gob.mx
          </a>
          ), junto con los antecedentes de escrituras, predial y fotografías.
        </p>
      </div>
    ),
  },
  {
    id: 'subdivision-fusion',
    categoria: 'tramites',
    pregunta: '¿Qué requiero si mi predio se dividió o se fusionó con otro?',
    respuesta: (
      <p>
        Toda división (subdivisión o fraccionamiento) o fusión de predios requiere acompañar el <strong>proyecto técnico autorizado previamente por la Dirección de Desarrollo Urbano Municipal</strong>, incluyendo el croquis detallado con las poligonales resultantes, superficies de cada fracción, colindancias y servidumbres de paso si las hubiere.
      </p>
    ),
  },

  // Pagos en Línea y Openpay
  {
    id: 'metodos-pago',
    categoria: 'pagos',
    pregunta: '¿Qué métodos de pago acepta la plataforma?',
    destacada: true,
    respuesta: (
      <div className="space-y-2">
        <p>El portal cuenta con 3 modalidades de pago electrónico y presencial:</p>
        <ol className="list-decimal pl-5 space-y-1">
          <li>
            <strong>Tarjetas bancarias de crédito y débito:</strong> Visa, MasterCard y American Express, con acreditación instantánea.
          </li>
          <li>
            <strong>Transferencia bancaria SPEI:</strong> Se genera una cuenta CLABE interbancaria única por trámite, la cual puedes liquidar desde la app de tu banco con acreditación en minutos.
          </li>
          <li>
            <strong>Pago en efectivo (Red Paynet):</strong> Línea de captura con código de barras para liquidar en tiendas de conveniencia afiliadas (7-Eleven, Farmacias del Ahorro, Circle K, Extra, etc.).
          </li>
        </ol>
      </div>
    ),
  },
  {
    id: 'seguridad-openpay',
    categoria: 'pagos',
    pregunta: '¿Es seguro ingresar los datos de mi tarjeta en este portal?',
    destacada: true,
    respuesta: (
      <div className="space-y-2">
        <p>
          <strong>Totalmente seguro.</strong> El H. Ayuntamiento de Coatzacoalcos <strong>nunca guarda ni tiene acceso a los datos de tu tarjeta bancaria ni a tu código CVV</strong>.
        </p>
        <p>
          Las transacciones son procesadas directamente por la pasarela financiera <strong>Openpay (Grupo Financiero BBVA)</strong> mediante un canal cifrado de extremo a extremo, bajo el estándar internacional de máxima seguridad <strong>PCI-DSS Nivel 1</strong>. Asimismo, se cuenta con validación reforzada <strong>3D Secure</strong> para autorizar el cargo con tu banco emisor.
        </p>
      </div>
    ),
  },
  {
    id: 'comprobante-pago',
    categoria: 'pagos',
    pregunta: '¿Dónde obtengo mi comprobante de pago oficial?',
    respuesta: (
      <p>
        Una vez confirmado el pago por la entidad financiera, el sistema genera de manera inmediata el <strong>Recibo Oficial de Ingresos</strong> con folio institucional, sello digital y código QR. Podrás descargarlo en formato PDF en cualquier momento desde tu panel de usuario o recibirlo en tu correo electrónico registrado.
      </p>
    ),
  },
  {
    id: 'cargos-duplicados',
    categoria: 'pagos',
    pregunta: '¿Qué hago si se realizó un cargo doble o no se reflejó mi pago?',
    respuesta: (
      <p>
        En caso de una intermitencia bancaria donde veas reflejado el cargo en tu estado de cuenta pero el trámite no cambie a estado pagado, o si se duplicó el cobro, comunícate inmediatamente a{' '}
        <a href="mailto:catastro@pakofx.online" className="text-primary underline font-medium">
          catastro@pakofx.online
        </a>{' '}
        o acude a la Tesorería Municipal con tu comprobante bancario (número de autorización o clave de rastreo SPEI) dentro de los 30 días naturales posteriores para realizar la conciliación bancaria.
      </p>
    ),
  },

  // Validación y Verificación
  {
    id: 'validez-oficial',
    categoria: 'validacion',
    pregunta: '¿Los documentos descargados tienen la misma validez que los expedidos en ventanilla?',
    destacada: true,
    respuesta: (
      <p>
        <strong>Sí, tienen plena validez oficial y legal.</strong> Los certificados y cédulas emitidos digitalmente cuentan con <strong>Firma Electrónica Avanzada</strong> de la persona titular de la Dirección de Catastro Municipal, sello criptográfico institucional de tiempo y código bidimensional QR verificable en tiempo real, conforme a la <em>Ley de Firma Electrónica del Estado de Veracruz</em> y el <em>Código de Procedimientos Administrativos</em>.
      </p>
    ),
  },
  {
    id: 'como-verificar',
    categoria: 'validacion',
    pregunta: '¿Cómo puedo verificar la autenticidad de un documento catastral?',
    respuesta: (
      <div className="space-y-2">
        <p>Cualquier ciudadano, notaría o institución financiera puede verificar un documento mediante dos vías:</p>
        <ol className="list-decimal pl-5 space-y-1">
          <li>
            <strong>Escaneando el código QR</strong> impreso en el documento con la cámara de su teléfono móvil, lo que abrirá directamente el validador oficial del Ayuntamiento.
          </li>
          <li>
            Ingresando al apartado <Link to="/verificar" className="text-primary underline font-medium">Verificar documento</Link> de este portal y pegando el enlace o ingresando el código de verificación del QR.
          </li>
        </ol>
      </div>
    ),
  },
  {
    id: 'clave-catastral-explicacion',
    categoria: 'validacion',
    pregunta: '¿Cómo se compone y dónde encuentro mi clave catastral?',
    respuesta: (
      <div className="space-y-2">
        <p>
          La clave catastral en el Estado de Veracruz consta de <strong>22 dígitos numéricos</strong> que identifican geográficamente la ubicación del predio:
        </p>
        <p className="font-mono text-sd bg-muted px-2.5 py-1.5 rounded border border-border w-fit">
          30 (Estado) - 040 (Municipio) - Zona - Manzana - Lote - Nivel - Condominio
        </p>
        <p>
          Puedes localizarla en la parte superior izquierda de tu recibo del impuesto predial o en el texto de tu escritura de propiedad.
        </p>
      </div>
    ),
  },

  // Cuentas y Seguridad
  {
    id: 'segundo-factor',
    categoria: 'cuentas',
    pregunta: '¿Qué es el segundo factor de autenticación (TOTP) y por qué se solicita?',
    respuesta: (
      <p>
        Es una medida de seguridad reforzada recomendada por el Sistema Nacional de Diseño para proteger la información patrimonial del contribuyente. Al activar el segundo factor, además de tu contraseña se solicita un código temporal de 6 dígitos generado por una aplicación autenticadora (como Google Authenticator, Microsoft Authenticator o Authy), evitando accesos no autorizados a tus predios aun si tu contraseña fuera vulnerada.
      </p>
    ),
  },
  {
    id: 'olvide-contrasena',
    categoria: 'cuentas',
    pregunta: '¿Qué hago si olvidé mi contraseña de acceso?',
    respuesta: (
      <p>
        En la pantalla de acceso da clic en <Link to="/recuperar" className="text-primary underline font-medium">¿Olvidaste tu contraseña?</Link>, ingresa tu correo electrónico registrado y te enviaremos de inmediato un enlace seguro con vigencia de 30 minutos para que puedas crear una nueva clave.
      </p>
    ),
  },
  {
    id: 'notarios-acceso',
    categoria: 'cuentas',
    pregunta: '¿Cómo puede usar el portal una notaría?',
    respuesta: 'Una notaría usa una cuenta de persona moral. Para consultar un predio ajeno necesita la autorización de su propietario o acreditar su representación mediante el instrumento correspondiente.',
  },

  // Atención y Horarios
  {
    id: 'donde-acudo',
    categoria: 'atencion',
    pregunta: '¿Dónde están ubicadas las oficinas para atención presencial?',
    destacada: true,
    respuesta: (
      <div className="space-y-2">
        <p>
          Las oficinas de la Dirección de Catastro Municipal se encuentran en la <strong>Planta Baja del Palacio Municipal</strong> de Coatzacoalcos:
        </p>
        <p className="text-sd">
          <strong>Dirección:</strong> Av. Ignacio Zaragoza No. 404, Colonia Centro, C.P. 96400, Coatzacoalcos, Veracruz.
        </p>
        <p className="text-sd">
          <strong>Horario de ventanilla:</strong> Lunes a viernes de 8:00 a 15:00 horas (días hábiles).
        </p>
      </div>
    ),
  },
  {
    id: 'contacto-soporte',
    categoria: 'atencion',
    pregunta: '¿Cuáles son los canales de atención telefónica y soporte técnico?',
    respuesta: (
      <ul className="list-disc pl-5 space-y-1">
        <li>
          <strong>Conmutador:</strong> 921 000 0000, extensión 1200.
        </li>
        <li>
          <strong>Correo de trámites generales:</strong>{' '}
          <a href="mailto:catastro@pakofx.online" className="text-primary underline">
            catastro@pakofx.online
          </a>
        </li>
        <li>
          <strong>Mesa de avalúos y valor catastral:</strong>{' '}
          <a href="mailto:certificado.valor@coatzacoalcos.gob.mx" className="text-primary underline">
            certificado.valor@coatzacoalcos.gob.mx
          </a>
        </li>
        <li>
          <strong>Unidad de Transparencia:</strong> 921 211 0800, ext. 1454 (
          <a href="mailto:transparencia@coatzacoalcos.gob.mx" className="text-primary underline">
            transparencia@coatzacoalcos.gob.mx
          </a>
          ).
        </li>
      </ul>
    ),
  },
]

function textoDe(nodo: ReactNode): string {
  return Children.toArray(nodo).map((hijo) => {
    if (isValidElement<{ children?: ReactNode }>(hijo)) return textoDe(hijo.props.children)
    return typeof hijo === 'string' || typeof hijo === 'number' ? String(hijo) : ''
  }).join(' ')
}

const preguntas = PREGUNTAS.map((item) => ({
  ...item,
  textoBusqueda: `${item.pregunta} ${textoDe(item.respuesta)}`.toLocaleLowerCase('es-MX'),
}))

const CATEGORIAS = [
  { id: 'todas', etiqueta: 'Todas las preguntas', icono: Sparkles },
  { id: 'tramites', etiqueta: 'Trámites y Cédulas', icono: FileText },
  { id: 'pagos', etiqueta: 'Pagos y Openpay', icono: CreditCard },
  { id: 'validacion', etiqueta: 'Validación y QR', icono: QrCode },
  { id: 'cuentas', etiqueta: 'Cuentas y Seguridad', icono: Lock },
  { id: 'atencion', etiqueta: 'Oficinas y Horarios', icono: MapPin },
] as const

function PaginaAyuda() {
  const [categoriaSeleccionada, setCategoriaSeleccionada] = useState<string>('todas')
  const [busqueda, setBusqueda] = useState<string>('')
  const inputId = useId()

  const preguntasFiltradas = useMemo(() => {
    const q = busqueda.trim().toLowerCase()
    return preguntas.filter((pregunta) =>
      (categoriaSeleccionada === 'todas' || pregunta.categoria === categoriaSeleccionada) &&
      pregunta.textoBusqueda.includes(q),
    )
  }, [categoriaSeleccionada, busqueda])

  return (
    <article className="mx-auto flex max-w-5xl flex-col gap-10 px-4 py-12 sm:px-6">
      <BannerMunicipal foto={escollera} />
      {/* Encabezado */}
      <header className="flex flex-col gap-4 border-b border-border pb-8">
        <div className="flex flex-wrap items-center gap-2 text-sd font-medium text-muted-foreground">
          <span className="inline-flex items-center gap-1.5 rounded-full bg-secondary px-3 py-0.5 text-secondary-foreground">
            <Landmark aria-hidden className="size-3.5" />
            H. Ayuntamiento de Coatzacoalcos
          </span>
          <span aria-hidden className="hidden text-border sm:inline">•</span>
          <span>Centro de Ayuda al Contribuyente</span>
        </div>

        <h1 className="font-serif text-h1 font-normal tracking-tight text-foreground">
          Preguntas Frecuentes
        </h1>

        <p className="max-w-3xl text-b1 text-muted-foreground">
          Encuentra orientación clara sobre los requisitos para expedición de cédulas catastrales, avalúos, pago de derechos con Openpay, validación de firmas digitales y horarios de atención municipal.
        </p>

        {/* Buscador en Vivo */}
        <div className="relative mt-2 w-full">
          <label htmlFor={inputId} className="sr-only">
            Buscar preguntas frecuentes
          </label>
          <Search aria-hidden className="pointer-events-none absolute left-3.5 top-1/2 -translate-y-1/2 size-4 text-muted-foreground" />
          <Input
            id={inputId}
            type="search"
            value={busqueda}
            onChange={(e) => setBusqueda(e.target.value)}
            placeholder="Buscar por palabra clave (ej. predial, Openpay, cédula, vigencia, notario)..."
            className="pl-10"
          />
        </div>

        {/* Filtros por Categoría */}
        <div role="group" aria-label="Categorías de preguntas" className="grid grid-cols-2 gap-2 pt-2 sm:grid-cols-3 lg:grid-cols-6">
          {CATEGORIAS.map((cat) => {
            const Icono = cat.icono
            const activa = categoriaSeleccionada === cat.id
            return (
              <Button
                key={cat.id}
                type="button"
                variant={activa ? 'default' : 'outline'}
                aria-pressed={activa}
                onClick={() => setCategoriaSeleccionada(cat.id)}
                className={`inline-flex min-h-11 min-w-0 items-center justify-center gap-1.5 rounded-lg border px-2 py-1.5 text-center text-sd leading-tight font-medium transition-colors ${
                  activa
                    ? 'border-primary bg-primary text-primary-foreground shadow-sm'
                    : 'border-border bg-card text-muted-foreground hover:bg-muted hover:text-foreground'
                }`}
              >
                <Icono aria-hidden className="size-3.5 shrink-0" />
                {cat.etiqueta}
              </Button>
            )
          })}
        </div>
      </header>

      {/* Listado de Preguntas */}
      <section className="flex flex-col gap-4">
        {preguntasFiltradas.length === 0 ? (
          <div className="flex flex-col items-center justify-center gap-3 rounded-lg border border-dashed border-border p-12 text-center">
            <HelpCircle aria-hidden className="size-10 text-muted-foreground" />
            <h2 className="text-sh1 font-semibold text-foreground">No encontramos preguntas con ese término</h2>
            <p className="max-w-md text-sd text-muted-foreground">
              Intenta con otra palabra clave o revisa los filtros de categorías. También puedes comunicarte directamente con la Dirección de Catastro.
            </p>
            <Button
              type="button"
              variant="secondary"
              onClick={() => {
                setBusqueda('')
                setCategoriaSeleccionada('todas')
              }}
              className="mt-2 rounded-md bg-secondary px-4 py-2 text-sd font-medium text-secondary-foreground transition-colors hover:bg-secondary/80"
            >
              Restablecer filtros
            </Button>
          </div>
        ) : (
          <div className="flex flex-col gap-3">
            {preguntasFiltradas.map((item) => (
              <details
                data-categoria={item.categoria}
                key={item.id}
                className="group rounded-lg border border-border bg-card shadow-sm transition-colors open:bg-card/95 open:ring-1 open:ring-border"
              >
                <summary className="grid cursor-pointer grid-cols-[auto_minmax(0,1fr)_auto] items-start gap-3 rounded-lg p-4 font-medium text-foreground transition-colors hover:text-primary focus:outline-none focus-visible:ring-2 focus-visible:ring-ring sm:p-5">
                    <span aria-hidden className="flex size-7 items-center justify-center rounded-full bg-secondary text-secondary-foreground text-sd font-bold">
                      ?
                    </span>
                    <span className="self-center text-b1 font-semibold text-foreground">{item.pregunta}</span>
                  <ChevronDown aria-hidden className="mt-1 size-5 text-muted-foreground transition-transform duration-200 group-open:rotate-180" />
                </summary>
                <div className="border-t border-border/60 pt-3 pr-4 pb-5 pl-14 text-b1 text-muted-foreground sm:pr-5 sm:pl-15">
                  {item.respuesta}
                </div>
              </details>
            ))}
          </div>
        )}
      </section>

      {/* Bloque de Contacto Directo */}
      <section aria-labelledby="ayuda-contacto" className="mt-6 rounded-lg border-2 border-progress bg-progress/5 p-6 sm:p-8">
        <div className="flex flex-col gap-4 md:flex-row md:items-start md:justify-between">
          <div className="space-y-1">
            <h2 id="ayuda-contacto" className="text-sh1 font-bold">¿Aún tienes dudas sobre tu trámite?</h2>
            <p className="text-sd text-muted-foreground">
              El personal de la Dirección de Catastro Municipal y de la Tesorería te atiende con gusto.
            </p>
          </div>
          <div className="grid gap-3 md:shrink-0">
            <Button asChild className="w-full px-3 text-sd has-[>svg]:px-3">
              <a href="mailto:catastro@pakofx.online"><Mail aria-hidden /> Enviar Correo</a>
            </Button>
            <Button asChild variant="ghost" className="w-full whitespace-normal border border-border bg-card px-3 text-center text-sd text-card-foreground shadow-sm has-[>svg]:px-3">
              <a href="tel:9210000000"><Phone aria-hidden className="text-primary" /> 921 000 0000 ext. 1200</a>
            </Button>
          </div>
        </div>

        <div className="mt-6 grid gap-4 border-t border-progress/35 pt-6 text-sd text-muted-foreground sm:grid-cols-3">
          <div className="flex items-start gap-2.5">
            <MapPin aria-hidden className="mt-0.5 size-4 shrink-0 text-primary" />
            <span>Palacio Municipal, Planta Baja. Av. Ignacio Zaragoza 404, Centro.</span>
          </div>
          <div className="flex items-start gap-2.5">
            <Clock aria-hidden className="mt-0.5 size-4 shrink-0 text-primary" />
            <span>Lunes a viernes de 8:00 a 15:00 horas (días hábiles).</span>
          </div>
          <div className="flex items-start gap-2.5">
            <FileCheck aria-hidden className="mt-0.5 size-4 shrink-0 text-primary" />
            <span>Atención a contribuyentes y notarías públicas.</span>
          </div>
        </div>
      </section>
    </article>
  )
}
