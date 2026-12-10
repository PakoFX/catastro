import { createFileRoute } from '@tanstack/react-router'
import {
  AlertCircle,
  Building2,
  Calendar,
  Download,
  ExternalLink,
  FileCheck,
  FileText,
  Landmark,
  Lock,
  Mail,
  MapPin,
  Phone,
  Scale,
  ShieldCheck,
  UserCheck,
} from 'lucide-react'

import { SeccionInformativa } from '@/components/marco/SeccionInformativa'
import { requisitoRepresentacionPredioAjeno } from '@/lib/fichas-servicios'

import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'

export const Route = createFileRoute('/_publico/privacidad')({
  head: () => ({ meta: [{ title: 'Aviso de Privacidad · Catastro Coatzacoalcos' }] }),
  component: PaginaAvisoPrivacidad,
})

function PaginaAvisoPrivacidad() {
  return (
    <article className="mx-auto flex [overflow-wrap:anywhere] max-w-5xl flex-col gap-10 px-4 py-12 sm:px-6">
      {/* Encabezado Institucional */}
      <header className="flex flex-col gap-4 border-b border-border pb-8">
        <div className="flex flex-wrap items-center gap-2 text-sd font-medium text-muted-foreground">
          <span className="inline-flex items-center gap-1.5 rounded-full bg-secondary px-3 py-0.5 text-secondary-foreground">
            <Landmark aria-hidden className="size-3.5" />
            H. Ayuntamiento de Coatzacoalcos, Veracruz
          </span>
          <span className="text-border">•</span>
          <span>Periodo Constitucional 2026–2029</span>
          <span className="text-border">•</span>
          <span>Dirección de Catastro Municipal</span>
        </div>

        <h1 className="font-serif text-h1 font-normal tracking-tight text-foreground">
          Aviso de Privacidad Integral y Específico
        </h1>

        <p className="max-w-4xl text-b1 text-muted-foreground">
          El H. Ayuntamiento de Coatzacoalcos, Veracruz, con domicilio en{' '}
          <strong className="text-foreground">Av. Ignacio Zaragoza No. 404, Colonia Centro, C.P. 96400</strong>, es el
          responsable del tratamiento y protección de los datos personales que nos proporcione. Los datos recabados son
          protegidos conforme a la{' '}
          <em className="text-foreground">Ley General de Protección de Datos Personales en Posesión de Sujetos Obligados</em>, la{' '}
          <em className="text-foreground">
            Ley Número 251 de Protección de Datos Personales en Posesión de Sujetos Obligados del Estado de Veracruz de Ignacio de la Llave
          </em>{' '}
          y demás normatividad aplicable.
        </p>

        <div className="flex flex-wrap items-center justify-between gap-3 rounded-lg border border-border bg-card p-4 shadow-sm">
          <div className="flex items-center gap-3">
            <ShieldCheck aria-hidden className="size-6 text-primary" />
            <div>
              <p className="text-sd font-semibold text-foreground">Portal Oficial de Transparencia Municipal</p>
              <p className="text-sd text-muted-foreground">
                Consulte el repositorio completo de avisos de privacidad y formatos de derechos ARCO.
              </p>
            </div>
          </div>
          <a
            href="https://transparencia.coatzacoalcos.gob.mx/avisos-de-privacidad/"
            target="_blank"
            rel="noopener noreferrer"
            className="inline-flex items-center gap-1.5 rounded-md border border-border bg-background px-3 py-1.5 text-sd font-medium text-foreground transition-colors hover:bg-muted"
          >
            transparencia.coatzacoalcos.gob.mx
            <ExternalLink aria-hidden className="size-3.5" />
          </a>
        </div>
      </header>

      {/* Navegación por Trámite y Plataforma */}
      <section className="flex flex-col gap-6">
        <div>
          <h2 className="font-serif text-sh1 font-normal text-foreground">Avisos por Trámite y Plataforma Digital</h2>
          <p className="text-sd text-muted-foreground">
            Seleccione el trámite o la sección de la plataforma para consultar los requisitos exactos, finalidades y descargar los documentos oficiales en formato PDF.
          </p>
        </div>

        <Tabs defaultValue="plataforma" className="w-full">
          <TabsList aria-label="Avisos por trámite" className="grid h-auto w-full grid-cols-2 md:grid-cols-4">
            <TabsTrigger className="min-h-11 min-w-0 whitespace-normal text-center leading-tight [&_svg]:hidden sm:[&_svg]:block" value="plataforma">
              <Lock aria-hidden className="mr-1.5 size-4" />
              Plataforma Digital
            </TabsTrigger>
            <TabsTrigger className="min-h-11 min-w-0 whitespace-normal text-center leading-tight [&_svg]:hidden sm:[&_svg]:block" value="cedulas">
              <FileText aria-hidden className="mr-1.5 size-4" />
              Cédulas Catastrales
            </TabsTrigger>
            <TabsTrigger className="min-h-11 min-w-0 whitespace-normal text-center leading-tight [&_svg]:hidden sm:[&_svg]:block" value="certificados">
              <Scale aria-hidden className="mr-1.5 size-4" />
              Certificados de Valor
            </TabsTrigger>
            <TabsTrigger className="min-h-11 min-w-0 whitespace-normal text-center leading-tight [&_svg]:hidden sm:[&_svg]:block" value="constancias">
              <FileCheck aria-hidden className="mr-1.5 size-4" />
              Constancias
            </TabsTrigger>
          </TabsList>

          {/* TAB 1: PLATAFORMA DIGITAL */}
          <TabsContent value="plataforma" className="mt-6 flex flex-col gap-6">
            <SeccionInformativa
              titulo="Tratamiento de Datos en la Plataforma Digital y Servicios en Línea"
              subtitulo="Catastro Municipal de Coatzacoalcos · Sistema Web"
            >
              <div className="flex flex-col gap-6 text-b1">
                <div>
                  <h3 className="text-sh1 font-semibold text-foreground">Finalidades del Sistema en Línea</h3>
                  <ul className="mt-2 flex flex-col gap-1.5 pl-5 list-disc text-muted-foreground">
                    <li>Gestionar el registro, autenticación segura y recuperación de accesos de ciudadanos y notarios públicos.</li>
                    <li>Permitir la consulta en línea del padrón catastral, estado de cuenta predial e historial de trámites.</li>
                    <li>Procesar solicitudes de cédulas, certificaciones y constancias con validez oficial, firma electrónica avanzada y sello digital verificable con código QR.</li>
                    <li>Generar líneas de captura y procesar pagos electrónicos de derechos catastrales mediante pasarela bancaria certificada.</li>
                    <li>Mantener una bitácora inmutable de auditoría institucional sobre cada consulta y modificación a los expedientes catastrales (conforme a los arts. 11 y 31 de la LGPDPPSO).</li>
                  </ul>
                </div>

                <div className="grid gap-4 md:grid-cols-2">
                  <div className="rounded-md border border-border bg-muted/40 p-4">
                    <h4 className="text-sd font-semibold text-foreground flex items-center gap-2">
                      <Lock aria-hidden className="size-4 text-primary" /> Datos recabados para la cuenta
                    </h4>
                    <p className="mt-1 text-sd text-muted-foreground">
                      Nombre completo, CURP, RFC, número de teléfono móvil, correo electrónico de contacto, contraseñas protegidas mediante algoritmo de derivación de claves criptográficas robusto (Argon2id) y llaves de autenticación de dos factores (TOTP RFC 6238 cifradas en reposo con AES-256-GCM).
                    </p>
                  </div>

                  <div className="rounded-md border border-border bg-muted/40 p-4">
                    <h4 className="text-sd font-semibold text-foreground flex items-center gap-2">
                      <ShieldCheck aria-hidden className="size-4 text-primary" /> Protección de Pagos y Tarjetas
                    </h4>
                    <p className="mt-1 text-sd text-muted-foreground">
                      <strong>Este sistema no almacena ni procesa números de tarjetas bancarias ni códigos de seguridad (CVV).</strong> Los pagos en línea se tokenizan de extremo a extremo a través de la pasarela bancaria autorizada Openpay, bajo estándares internacionales de seguridad PCI-DSS.
                    </p>
                  </div>
                </div>

                <div className="rounded-md border border-info-fg/30 bg-info-bg/30 p-4 text-sd text-foreground">
                  <p className="font-semibold">Declaración expresa sobre datos sensibles:</p>
                  <p className="mt-0.5 text-muted-foreground">
                    Se informa que este H. Ayuntamiento <strong>no recaba datos personales sensibles</strong> (origen étnico, convicciones religiosas, estado de salud o biométricos de carácter sensible) para los servicios catastrales.
                  </p>
                </div>
              </div>
            </SeccionInformativa>
          </TabsContent>

          {/* TAB 2: CÉDULAS CATASTRALES */}
          <TabsContent value="cedulas" className="mt-6 flex flex-col gap-6">
            <SeccionInformativa
              titulo="Aviso de Privacidad: Cédulas Catastrales"
              subtitulo="Expedición de cédula catastral y notificación de operaciones en la jurisdicción territorial"
            >
              <div className="flex flex-col gap-6 text-b1">
                <div>
                  <h3 className="text-sh1 font-semibold text-foreground">Finalidades del Tratamiento</h3>
                  <ol className="mt-2 flex flex-col gap-1.5 pl-5 list-decimal text-muted-foreground">
                    <li>Recabar la información de los particulares para la formación y conservación del banco de datos.</li>
                    <li>Expedir cédulas catastrales de su circunscripción territorial, previo pago de los derechos correspondientes.</li>
                    <li>Notificar a los interesados, por medio de la cédula catastral, el resultado de las operaciones catastrales en su jurisdicción.</li>
                    <li>Turnar periódicamente a la autoridad catastral del Estado toda modificación a los registros catastrales, conforme a lo establecido en la ley de la materia.</li>
                    <li>Establecer comunicación con la persona solicitante para informar sobre el estado, respuesta o resolución de su trámite.</li>
                  </ol>
                  <p className="mt-2 text-sd italic text-muted-foreground">Asimismo, se informa que no se efectuarán tratamientos adicionales.</p>
                </div>

                <div className="grid gap-6 md:grid-cols-2">
                  <div className="rounded-md border border-border p-4">
                    <h4 className="text-sd font-bold text-foreground">Requisitos: Personas Físicas</h4>
                    <ul className="mt-2 flex flex-col gap-1.5 pl-5 list-disc text-sd text-muted-foreground">
                      <li>Escritura o documento que acredite la propiedad/posesión del inmueble (original y copia).</li>
                      <li>Recibo del impuesto predial al corriente (original y copia).</li>
                      <li>Identificación oficial del propietario.</li>
                      <li>R.F.C. o C.U.R.P.</li>
                      <li>Plano o croquis con medidas de todas las construcciones existentes.</li>
                      <li>Fotografías impresas coincidentes con el plano o croquis presentado (no fotos de interiores).</li>
                      <li>Licencia de construcción (solo para las manifestaciones de construcción).</li>
                      <li>{requisitoRepresentacionPredioAjeno}</li>
                    </ul>
                  </div>

                  <div className="rounded-md border border-border p-4">
                    <h4 className="text-sd font-bold text-foreground">Requisitos: Personas Morales</h4>
                    <ul className="mt-2 flex flex-col gap-1.5 pl-5 list-disc text-sd text-muted-foreground">
                      <li>Escritura o documento que acredite la propiedad/posesión del inmueble (original y copia).</li>
                      <li>Recibo del impuesto predial al corriente (original y copia).</li>
                      <li>Identificación oficial del apoderado legal.</li>
                      <li>Registro Federal de Contribuyentes (R.F.C.).</li>
                      <li>Plano o croquis con medidas de todas las construcciones existentes.</li>
                      <li>Fotografías impresas coincidentes con el plano o croquis presentado (no fotos de interiores).</li>
                      <li>Licencia de construcción (solo para las manifestaciones de construcción).</li>
                      <li>{requisitoRepresentacionPredioAjeno}</li>
                      <li>Acta Constitutiva debidamente inscrita.</li>
                    </ul>
                  </div>
                </div>

                <div className="rounded-md bg-muted/50 p-4 text-sd">
                  <p className="font-semibold text-foreground">Fundamento legal específico:</p>
                  <p className="text-muted-foreground">
                    Artículo 72 fracción XIX incisos b, e, g, h, i y k de la <em>Ley Orgánica del Municipio Libre del Estado de Veracruz</em>; artículos 37 fracción XIX y 38 inciso f del <em>Reglamento Interno de la Administración Pública Municipal de Coatzacoalcos, Veracruz</em>.
                  </p>
                </div>

                <div className="flex flex-wrap gap-3 border-t border-border pt-4">
                  <a
                    href="/avisos/aviso-simplificado-cedulas-catastrales.pdf"
                    target="_blank"
                    rel="noopener noreferrer"
                    className="inline-flex items-center gap-2 rounded-md border border-border bg-card px-4 py-2 text-sd font-medium text-foreground transition-colors hover:bg-muted"
                  >
                    <Download aria-hidden className="size-4 text-primary" />
                    Descargar Aviso Simplificado (PDF)
                  </a>
                  <a
                    href="/avisos/aviso-integral-cedulas-catastrales.pdf"
                    target="_blank"
                    rel="noopener noreferrer"
                    className="inline-flex items-center gap-2 rounded-md border border-primary bg-primary px-4 py-2 text-sd font-medium text-primary-foreground transition-colors hover:bg-primary-hover"
                  >
                    <Download aria-hidden className="size-4" />
                    Descargar Aviso Integral Oficial (PDF)
                  </a>
                </div>
              </div>
            </SeccionInformativa>
          </TabsContent>

          {/* TAB 3: CERTIFICADOS DE VALOR */}
          <TabsContent value="certificados" className="mt-6 flex flex-col gap-6">
            <SeccionInformativa
              titulo="Aviso de Privacidad: Certificados de Valor Catastral"
              subtitulo="Expedición de avalúos, certificados de valor y determinación de base gravable"
            >
              <div className="flex flex-col gap-6 text-b1">
                <div>
                  <h3 className="text-sh1 font-semibold text-foreground">Finalidades del Tratamiento</h3>
                  <ol className="mt-2 flex flex-col gap-1.5 pl-5 list-decimal text-muted-foreground">
                    <li>Recabar la información de los particulares para la formación y conservación del banco de datos.</li>
                    <li>Expedir certificados de valor catastral y demás constancias de los registros catastrales de su circunscripción territorial, previo pago de los derechos correspondientes.</li>
                    <li>Turnar periódicamente a la autoridad catastral del Estado toda modificación a los registros catastrales, conforme a lo establecido en la ley de la materia.</li>
                    <li>Establecer comunicación con la persona solicitante para informar sobre el estado, respuesta o resolución de su solicitud.</li>
                  </ol>
                  <p className="mt-2 text-sd italic text-muted-foreground">Asimismo, se informa que no se efectuarán tratamientos adicionales.</p>
                </div>

                <div className="grid gap-6 md:grid-cols-2">
                  <div className="rounded-md border border-border p-4">
                    <h4 className="text-sd font-bold text-foreground">Requisitos: Personas Físicas</h4>
                    <ul className="mt-2 flex flex-col gap-1.5 pl-5 list-disc text-sd text-muted-foreground">
                      <li>
                        Seis tantos del formato <strong>DC – 016</strong> firmado y sellado por Notario Público (solicitarlo vía correo electrónico a{' '}
                        <a href="mailto:certificado.valor@coatzacoalcos.gob.mx" className="text-primary underline">
                          certificado.valor@coatzacoalcos.gob.mx
                        </a>).
                      </li>
                      <li>Copia de antecedentes de escrituras.</li>
                      <li>Copia del pago del recibo predial actualizado.</li>
                      <li>Plano y croquis con medidas del lote y las construcciones.</li>
                      <li>Fotos de exteriores del predio y construcciones (mínimo cuatro) a color y con fecha.</li>
                      <li>Copia del recibo de pago de derechos correspondientes.</li>
                      <li>En caso de subdivisión: proyecto autorizado por Desarrollo Urbano.</li>
                      <li>En caso de fusión: proyecto con croquis de lotes a fusionar especificando colindancias, superficies y construcciones.</li>
                    </ul>
                  </div>

                  <div className="rounded-md border border-border p-4">
                    <h4 className="text-sd font-bold text-foreground">Requisitos: Personas Morales</h4>
                    <ul className="mt-2 flex flex-col gap-1.5 pl-5 list-disc text-sd text-muted-foreground">
                      <li>Los mismos requisitos señalados para personas físicas.</li>
                      <li>Copia legible del Acta Constitutiva inscrita en el Registro Público.</li>
                      <li>Identificación oficial vigente del apoderado o representante legal.</li>
                      <li>Documentación adicional solicitada en ventanilla de ser necesario.</li>
                    </ul>
                  </div>
                </div>

                <div className="rounded-md bg-muted/50 p-4 text-sd">
                  <p className="font-semibold text-foreground">Fundamento legal específico:</p>
                  <p className="text-muted-foreground">
                    Artículo 72 fracción XIX incisos b, e, g, h y k de la <em>Ley Orgánica del Municipio Libre del Estado de Veracruz</em>; artículos 37 fracción XIX y 38 inciso f del <em>Reglamento Interno de la Administración Pública Municipal de Coatzacoalcos, Veracruz</em>.
                  </p>
                </div>

                <div className="flex flex-wrap gap-3 border-t border-border pt-4">
                  <a
                    href="/avisos/aviso-simplificado-certificado-valor-catastral.pdf"
                    target="_blank"
                    rel="noopener noreferrer"
                    className="inline-flex items-center gap-2 rounded-md border border-border bg-card px-4 py-2 text-sd font-medium text-foreground transition-colors hover:bg-muted"
                  >
                    <Download aria-hidden className="size-4 text-primary" />
                    Descargar Aviso Simplificado (PDF)
                  </a>
                  <a
                    href="/avisos/aviso-integral-certificados-valor-catastral.pdf"
                    target="_blank"
                    rel="noopener noreferrer"
                    className="inline-flex items-center gap-2 rounded-md border border-primary bg-primary px-4 py-2 text-sd font-medium text-primary-foreground transition-colors hover:bg-primary-hover"
                  >
                    <Download aria-hidden className="size-4" />
                    Descargar Aviso Integral Oficial (PDF)
                  </a>
                </div>
              </div>
            </SeccionInformativa>
          </TabsContent>

          {/* TAB 4: CONSTANCIAS CATASTRALES */}
          <TabsContent value="constancias" className="mt-6 flex flex-col gap-6">
            <SeccionInformativa
              titulo="Aviso de Privacidad: Constancias Catastrales"
              subtitulo="Expedición de constancias de registro, no adeudo y demás certificaciones"
            >
              <div className="flex flex-col gap-6 text-b1">
                <div>
                  <h3 className="text-sh1 font-semibold text-foreground">Finalidades del Tratamiento</h3>
                  <ol className="mt-2 flex flex-col gap-1.5 pl-5 list-decimal text-muted-foreground">
                    <li>Recabar la información de los particulares para la formación y conservación del banco de datos.</li>
                    <li>Expedir constancias de los registros catastrales de su circunscripción territorial, previo pago de los derechos correspondientes.</li>
                    <li>Turnar periódicamente a la autoridad catastral del Estado toda modificación a los registros catastrales, conforme a lo establecido en la ley de la materia.</li>
                    <li>Establecer comunicación con la persona solicitante para informar sobre el estado, respuesta o resolución de su trámite.</li>
                  </ol>
                  <p className="mt-2 text-sd italic text-muted-foreground">Asimismo, se informa que no se efectuarán tratamientos adicionales.</p>
                </div>

                <div className="grid gap-6 md:grid-cols-2">
                  <div className="rounded-md border border-border p-4">
                    <h4 className="text-sd font-bold text-foreground">Requisitos: Personas Físicas</h4>
                    <ul className="mt-2 flex flex-col gap-1.5 pl-5 list-disc text-sd text-muted-foreground">
                      <li>Escritura o documento que acredite la propiedad/posesión del inmueble (original y copia).</li>
                      <li>Recibo del impuesto predial al corriente (original y copia).</li>
                      <li>Identificación oficial del propietario.</li>
                      <li>RFC o CURP.</li>
                      <li>{requisitoRepresentacionPredioAjeno}</li>
                    </ul>
                  </div>

                  <div className="rounded-md border border-border p-4">
                    <h4 className="text-sd font-bold text-foreground">Requisitos: Personas Morales</h4>
                    <ul className="mt-2 flex flex-col gap-1.5 pl-5 list-disc text-sd text-muted-foreground">
                      <li>Escritura o documento que acredite la propiedad/posesión del inmueble (original y copia).</li>
                      <li>Recibo del impuesto predial al corriente (original y copia).</li>
                      <li>Acta Constitutiva.</li>
                      <li>Poder notarial del apoderado o representante.</li>
                      <li>Identificación oficial del apoderado legal.</li>
                      <li>Registro Federal de Contribuyentes (RFC).</li>
                    </ul>
                  </div>
                </div>

                <div className="rounded-md bg-muted/50 p-4 text-sd">
                  <p className="font-semibold text-foreground">Fundamento legal específico:</p>
                  <p className="text-muted-foreground">
                    Artículo 72 fracción XIX incisos f, h y k de la <em>Ley Orgánica del Municipio Libre del Estado de Veracruz</em>; artículos 37 fracción XIX y 38 inciso f del <em>Reglamento Interno de la Administración Pública Municipal de Coatzacoalcos, Veracruz</em>.
                  </p>
                </div>

                <div className="flex flex-wrap gap-3 border-t border-border pt-4">
                  <a
                    href="/avisos/aviso-simplificado-constancias-catastrales.pdf"
                    target="_blank"
                    rel="noopener noreferrer"
                    className="inline-flex items-center gap-2 rounded-md border border-border bg-card px-4 py-2 text-sd font-medium text-foreground transition-colors hover:bg-muted"
                  >
                    <Download aria-hidden className="size-4 text-primary" />
                    Descargar Aviso Simplificado (PDF)
                  </a>
                  <a
                    href="/avisos/aviso-integral-constancias-catastrales.pdf"
                    target="_blank"
                    rel="noopener noreferrer"
                    className="inline-flex items-center gap-2 rounded-md border border-primary bg-primary px-4 py-2 text-sd font-medium text-primary-foreground transition-colors hover:bg-primary-hover"
                  >
                    <Download aria-hidden className="size-4" />
                    Descargar Aviso Integral Oficial (PDF)
                  </a>
                </div>
              </div>
            </SeccionInformativa>
          </TabsContent>
        </Tabs>
      </section>

      {/* Transferencias de Datos */}
      <section className="flex flex-col gap-3 rounded-lg border border-border bg-card p-6 shadow-sm">
        <h2 className="flex items-center gap-2 text-sh1 font-semibold text-foreground">
          <Building2 aria-hidden className="size-5 text-primary" /> Transferencia de Datos Personales
        </h2>
        <p className="text-b1 text-muted-foreground">
          Se informa que <strong>no se realizarán transferencias de datos personales</strong>, salvo aquéllas que sean
          estrictamente necesarias para atender requerimientos de información de una autoridad competente, que estén
          debidamente fundados y motivados en términos de la ley aplicable, así como la remisión periódica que por mandato
          legal se turna a la autoridad catastral del Estado de Veracruz sobre las modificaciones registrales inmobiliarias.
        </p>
      </section>

      {/* Ejercicio de Derechos ARCO */}
      <section className="flex flex-col gap-6 rounded-lg border border-border bg-card p-6 shadow-sm">
        <div className="flex flex-col gap-1">
          <h2 className="flex items-center gap-2 text-sh1 font-semibold text-foreground">
            <UserCheck aria-hidden className="size-5 text-primary" /> Ejercicio de los Derechos ARCO
          </h2>
          <p className="text-sd text-muted-foreground">
            Acceso, Rectificación, Cancelación u Oposición de Datos Personales
          </p>
        </div>

        <p className="text-b1 text-muted-foreground">
          El titular de los datos personales, o en su caso su representante legal debidamente acreditado, podrá ejercer en todo momento sus derechos de:
        </p>

        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
          <div className="rounded-md border border-border bg-muted/30 p-3.5">
            <h3 className="text-sd font-bold text-foreground">Acceso</h3>
            <p className="mt-1 text-sd text-muted-foreground">
              Conocer qué datos personales nos ha proporcionado, para qué los utilizamos y las condiciones del uso que les damos.
            </p>
          </div>
          <div className="rounded-md border border-border bg-muted/30 p-3.5">
            <h3 className="text-sd font-bold text-foreground">Rectificación</h3>
            <p className="mt-1 text-sd text-muted-foreground">
              Solicitar la corrección de su información cuando esté desactualizada, sea inexacta o se encuentre incompleta.
            </p>
          </div>
          <div className="rounded-md border border-border bg-muted/30 p-3.5">
            <h3 className="text-sd font-bold text-foreground">Cancelación</h3>
            <p className="mt-1 text-sd text-muted-foreground">
              Solicitar que se elimine de nuestros registros o bases cuando considere que su tratamiento no se apega a la ley.
            </p>
          </div>
          <div className="rounded-md border border-border bg-muted/30 p-3.5">
            <h3 className="text-sd font-bold text-foreground">Oposición</h3>
            <p className="mt-1 text-sd text-muted-foreground">
              Oponerse al uso de sus datos para fines específicos, siempre que no sea un requisito obligatorio por disposición legal.
            </p>
          </div>
        </div>

        {/* Requisitos formales */}
        <div className="flex flex-col gap-3 rounded-md border border-border bg-muted/20 p-5">
          <h3 className="text-sh1 font-semibold text-foreground">Requisitos para presentar su solicitud ARCO:</h3>
          <ol className="flex flex-col gap-2 pl-5 list-decimal text-sd text-muted-foreground">
            <li>
              <strong>Nombre del titular</strong> y su domicilio o cualquier otro medio para recibir notificaciones.
            </li>
            <li>
              <strong>Documentos que acrediten la identidad</strong> del titular y, en su caso, la personalidad e identidad de su representante legal.
            </li>
            <li>
              De ser posible, el <strong>área responsable</strong> que trata los datos personales ante la cual se presenta la solicitud (Dirección de Catastro Municipal).
            </li>
            <li>
              <strong>Descripción clara y precisa</strong> de los datos personales respecto de los que se busca ejercer alguno de los derechos ARCO.
            </li>
            <li>
              <strong>Descripción del derecho ARCO</strong> que se pretende ejercer o lo que solicita la persona titular.
            </li>
            <li>
              Cualquier otro elemento o documento que facilite la <strong>localización de los datos personales</strong>.
            </li>
          </ol>

          <div className="mt-2 text-sd text-muted-foreground space-y-2">
            <p>
              • <em>Para rectificación:</em> Deberá indicar las modificaciones a realizarse y aportar la documentación oficial que sustente su petición.
            </p>
            <p>
              • <em>Para cancelación:</em> Deberá expresar las causas que motivan la supresión de la información.
            </p>
            <p>
              • <em>Para oposición:</em> Deberá señalar los motivos que justifican se finalice el tratamiento y el daño o perjuicio que le causaría.
            </p>
          </div>
        </div>

        {/* Plazos de respuesta */}
        <div className="rounded-md border border-border bg-card p-4">
          <h3 className="text-sd font-semibold text-foreground flex items-center gap-2">
            <Calendar aria-hidden className="size-4 text-primary" /> Plazos Legales de Atención y Respuesta
          </h3>
          <p className="mt-1 text-sd text-muted-foreground">
            La Unidad de Transparencia responderá en un plazo máximo de <strong>20 días hábiles</strong> contados a partir del día siguiente a la recepción de la solicitud (plazo ampliable por <strong>10 días hábiles adicionales</strong> previa notificación motivada). De resultar procedente, se hará efectivo dentro de los <strong>15 días hábiles</strong> siguientes a la fecha de notificación de la respuesta.
          </p>
        </div>

        {/* Canales de atención ARCO */}
        <div className="grid gap-4 md:grid-cols-2">
          <div className="rounded-md border border-border p-4">
            <p className="text-sd font-bold text-foreground">Vía Electrónica (Plataforma Nacional y Correo):</p>
            <ul className="mt-2 flex flex-col gap-2 text-sd text-muted-foreground">
              <li>
                <strong>Plataforma Nacional de Transparencia (PNT):</strong>{' '}
                <a
                  href="https://www.plataformadetransparencia.org.mx/Inicio"
                  target="_blank"
                  rel="noopener noreferrer"
                  className="text-primary underline break-all"
                >
                  plataformadetransparencia.org.mx <ExternalLink aria-hidden className="inline size-3" />
                </a>
              </li>
              <li>
                <strong>Correo Oficial:</strong>{' '}
                <a href="mailto:transparencia@coatzacoalcos.gob.mx" className="text-primary underline">
                  transparencia@coatzacoalcos.gob.mx
                </a>
              </li>
              <li>
                <strong>Formatos descargables:</strong>{' '}
                <a
                  href="https://transparencia.coatzacoalcos.gob.mx/"
                  target="_blank"
                  rel="noopener noreferrer"
                  className="text-primary underline break-all"
                >
                  transparencia.coatzacoalcos.gob.mx <ExternalLink aria-hidden className="inline size-3" />
                </a>
              </li>
            </ul>
          </div>

          <div className="rounded-md border border-border p-4">
            <p className="text-sd font-bold text-foreground">Vía Presencial en Unidad de Transparencia:</p>
            <ul className="mt-2 flex flex-col gap-1.5 text-sd text-muted-foreground">
              <li className="flex items-start gap-2">
                <MapPin aria-hidden className="size-4 shrink-0 text-primary mt-0.5" />
                <span>Miguel Ángel de Quevedo No. 209, 4to Piso, Colonia Centro, Coatzacoalcos, Veracruz, C.P. 96400.</span>
              </li>
              <li className="flex items-center gap-2">
                <Phone aria-hidden className="size-4 shrink-0 text-primary" />
                <span>921 211 0800, Ext. 1454</span>
              </li>
              <li className="flex items-center gap-2">
                <Mail aria-hidden className="size-4 shrink-0 text-primary" />
                <span>transparencia@coatzacoalcos.gob.mx</span>
              </li>
            </ul>
          </div>
        </div>
      </section>

      {/* Cambios y Modificaciones */}
      <section className="flex flex-col gap-2 border-t border-border pt-6 text-sd text-muted-foreground">
        <h2 className="font-semibold text-foreground flex items-center gap-2">
          <AlertCircle aria-hidden className="size-4 text-primary" /> Modificaciones al Aviso de Privacidad
        </h2>
        <p>
          En caso de que exista cualquier cambio o actualización a este aviso de privacidad derivado de reformas legislativas, criterios jurisdiccionales o requerimientos operativos, se notificará a través de este portal y mediante el sitio oficial:{' '}
          <a
            href="https://transparencia.coatzacoalcos.gob.mx/avisos-de-privacidad/"
            target="_blank"
            rel="noopener noreferrer"
            className="text-primary underline break-all"
          >
            https://transparencia.coatzacoalcos.gob.mx/avisos-de-privacidad/ <ExternalLink aria-hidden className="inline size-3" />
          </a>.
        </p>
        <p className="mt-2 font-medium text-foreground">
          Fecha de última actualización oficial: <time dateTime="2026-06-30">30 de junio de 2026</time>.
        </p>
      </section>
    </article>
  )
}
