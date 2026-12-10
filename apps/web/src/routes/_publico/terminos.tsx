import { Link, createFileRoute } from '@tanstack/react-router'
import {
  Building2,
  Calendar,
  CreditCard,
  FileCheck,
  Landmark,
  Lock,
  Mail,
  MapPin,
  Phone,
  Receipt,
  ShieldCheck,
  UserCheck,
} from 'lucide-react'

import { SeccionInformativa } from '@/components/marco/SeccionInformativa'

export const Route = createFileRoute('/_publico/terminos')({
  head: () => ({ meta: [{ title: 'Términos de Uso · Catastro Coatzacoalcos' }] }),
  component: PaginaTerminosUso,
})

function PaginaTerminosUso() {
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
          Términos y Condiciones de Uso del Portal Digital
        </h1>

        <p className="max-w-4xl text-b1 text-muted-foreground">
          Los presentes Términos y Condiciones regulan el acceso, navegación y uso del portal oficial de la Dirección de
          Catastro del H. Ayuntamiento de Coatzacoalcos, Veracruz, así como la tramitación en línea de cédulas catastrales,
          certificados de valor catastral, constancias y el pago de derechos correspondientes.
        </p>

        {/* Resumen de aceptación */}
        <div className="flex items-start gap-3 rounded-lg border border-border bg-card p-4 shadow-sm">
          <ShieldCheck aria-hidden className="size-5 shrink-0 text-primary mt-0.5" />
          <p className="text-sd text-muted-foreground">
            El acceso, registro o utilización de los servicios digitales puestos a disposición a través de este portal
            implica la aceptación plena, expresa y sin reservas de todas las disposiciones contenidas en estos términos,
            así como en el{' '}
            <Link to="/privacidad" className="font-medium text-primary underline">
              Aviso de Privacidad
            </Link>.
          </p>
        </div>
      </header>

      {/* 1. Marco Institucional y Sujeto Responsable */}
      <SeccionInformativa titulo="1. Identidad Institucional y Prestador del Servicio">
        <p className="text-b1 text-muted-foreground">
          El portal digital es operado por el <strong className="text-foreground">H. Ayuntamiento de Coatzacoalcos, Veracruz</strong>,
          a través de su Dirección de Catastro Municipal, con domicilio oficial en:
        </p>
        <div className="grid gap-3 sm:grid-cols-2 rounded-md border border-border bg-muted/30 p-4 text-sd">
          <div className="flex items-start gap-2.5">
            <MapPin aria-hidden className="size-4 shrink-0 text-primary mt-0.5" />
            <span>
              <strong>Domicilio:</strong> Av. Ignacio Zaragoza No. 404, Colonia Centro, C.P. 96400, Coatzacoalcos, Ver.
            </span>
          </div>
          <div className="flex items-center gap-2.5">
            <Phone aria-hidden className="size-4 shrink-0 text-primary" />
            <span>
              <strong>Atención:</strong> 921 000 0000, ext. 1200 (Lunes a viernes de 8:00 a 15:00 h).
            </span>
          </div>
          <div className="flex items-center gap-2.5 sm:col-span-2">
            <Mail aria-hidden className="size-4 shrink-0 text-primary" />
            <span>
              <strong>Correo institucional:</strong>{' '}
              <a href="mailto:catastro@pakofx.online" className="text-primary underline">
                catastro@pakofx.online
              </a>
            </span>
          </div>
        </div>
      </SeccionInformativa>

      {/* 2. Procesamiento de Pagos con Openpay (Cláusula obligatoria de Openpay / BBVA) */}
      <SeccionInformativa titulo="2. Procesamiento de Pagos Electrónicos y Pasarela Openpay">
        <div className="rounded-lg border-2 border-primary/20 bg-card p-6 shadow-sm flex flex-col gap-4">
          <div className="flex items-center gap-3 border-b border-border pb-3">
            <CreditCard aria-hidden className="size-6 text-primary" />
            <div>
              <h3 className="text-sh1 font-bold text-foreground">
                Pasarela de Pago Segura: Openpay (Grupo Financiero BBVA)
              </h3>
              <p className="text-sd text-muted-foreground">
                Cumplimiento normativo y estándares de seguridad para transacciones electrónicas
              </p>
            </div>
          </div>

          <div className="space-y-3 text-b1 text-muted-foreground">
            <p>
              Los pagos electrónicos realizados a través de este portal para la liquidación de derechos catastrales,
              cédulas, certificaciones y constancias son procesados a través de la pasarela de pagos autorizada{' '}
              <strong className="text-foreground">Openpay S.A. de C.V.</strong> (una empresa de Grupo BBVA México),
              entidad debidamente regulada y supervisada por la Comisión Nacional Bancaria y de Valores (CNBV) y el Banco
              de México (Banxico).
            </p>

            <div className="rounded-md border border-border bg-muted/40 p-4 text-sd space-y-2">
              <p className="font-semibold text-foreground flex items-center gap-2">
                <Lock aria-hidden className="size-4 text-primary" /> Estándar Internacional PCI-DSS y No Almacenamiento de Tarjetas:
              </p>
              <p>
                <strong>El H. Ayuntamiento de Coatzacoalcos no almacena ni procesa en sus servidores datos bancarios confidenciales</strong>{' '}
                (como números completos de tarjeta de crédito o débito, fechas de vencimiento o códigos de validación CVV/CVC).
                La información de la tarjeta viaja cifrada de extremo a extremo directamente desde el navegador del usuario hacia
                los servidores seguros de Openpay mediante tokenización criptográfica, en estricto cumplimiento con la certificación{' '}
                <strong>PCI-DSS Nivel 1 (Payment Card Industry Data Security Standard)</strong>.
              </p>
            </div>

            <div className="rounded-md border border-border bg-muted/40 p-4 text-sd space-y-2">
              <p className="font-semibold text-foreground flex items-center gap-2">
                <ShieldCheck aria-hidden className="size-4 text-primary" /> Herramientas Antifraude y Sesión de Dispositivo (OpenControl):
              </p>
              <p>
                Con la finalidad de salvaguardar la seguridad de las transacciones financieras y prevenir cargos no autorizados,
                usurpación de identidad o fraudes cibernéticos, la pasarela Openpay emplea el sistema de prevención{' '}
                <strong>OpenControl</strong>, el cual recopila y analiza identificadores técnicos de la sesión del dispositivo{' '}
                (<em>device session ID</em>) y características del entorno de navegación al momento de efectuar la transacción.
              </p>
            </div>

            <div className="rounded-md border border-border bg-muted/40 p-4 text-sd space-y-2">
              <p className="font-semibold text-foreground flex items-center gap-2">
                <UserCheck aria-hidden className="size-4 text-primary" /> Protocolo de Autenticación Bancaria 3D Secure (3DS):
              </p>
              <p>
                Para transacciones con tarjetas bancarias participantes, el sistema cuenta con integración de autenticación
                reforzada <strong>3D Secure (Verified by Visa, Mastercard Identity Check y American Express SafeKey)</strong>,
                en donde la institución financiera emisora de su tarjeta podrá solicitarle un código de verificación de un solo
                uso (OTP) enviado vía SMS o aplicación bancaria móvil para autorizar el cargo.
              </p>
            </div>
          </div>
        </div>
      </SeccionInformativa>

      {/* 3. Métodos de Pago, Tiempos de Acreditación y Comprobantes */}
      <SeccionInformativa titulo="3. Métodos de Pago Disponibles y Acreditación de Derechos">
        <p className="text-b1 text-muted-foreground">
          Los derechos de expedición de trámites catastrales pueden liquidarse a través de los siguientes canales habilitados:
        </p>

        <div className="grid gap-4 md:grid-cols-3">
          <div className="rounded-md border border-border bg-card p-4 shadow-sm flex flex-col justify-between">
            <div>
              <div className="flex items-center gap-2 text-sh1 font-bold text-foreground">
                <CreditCard aria-hidden className="size-4 text-primary" /> Tarjeta de Crédito y Débito
              </div>
              <p className="mt-2 text-sd text-muted-foreground">
                Aceptación de tarjetas Visa, Mastercard y American Express emitidas en territorio nacional o en el extranjero.
              </p>
            </div>
            <div className="mt-4 pt-3 border-t border-border text-sd font-medium text-success-fg">
              Acreditación: Inmediata (en tiempo real)
            </div>
          </div>

          <div className="rounded-md border border-border bg-card p-4 shadow-sm flex flex-col justify-between">
            <div>
              <div className="flex items-center gap-2 text-sh1 font-bold text-foreground">
                <Building2 aria-hidden className="size-4 text-primary" /> Transferencia SPEI
              </div>
              <p className="mt-2 text-sd text-muted-foreground">
                Generación de una CLABE interbancaria única de 18 dígitos asignada a su orden de pago con fecha de vigencia establecida.
              </p>
            </div>
            <div className="mt-4 pt-3 border-t border-border text-sd font-medium text-foreground">
              Acreditación: Minutos (al confirmarse por Banxico)
            </div>
          </div>

          <div className="rounded-md border border-border bg-card p-4 shadow-sm flex flex-col justify-between">
            <div>
              <div className="flex items-center gap-2 text-sh1 font-bold text-foreground">
                <Receipt aria-hidden className="size-4 text-primary" /> Pago en Efectivo (Red Paynet)
              </div>
              <p className="mt-2 text-sd text-muted-foreground">
                Línea de captura con código de barras para liquidar en tiendas de conveniencia afiliadas (7-Eleven, Farmacias del Ahorro, Circle K, etc.).
              </p>
            </div>
            <div className="mt-4 pt-3 border-t border-border text-sd font-medium text-muted-foreground">
              Acreditación: Conforme a la red comercial (horas hábiles)
            </div>
          </div>
        </div>
      </SeccionInformativa>

      {/* 4. Naturaleza Fiscal y Emisión de Documentos Oficiales */}
      <SeccionInformativa titulo="4. Naturaleza Fiscal de los Derechos y Validez de Documentos">
        <div className="space-y-3 text-b1 text-muted-foreground">
          <p>
            Los cobros efectuados corresponden al pago de derechos legalmente establecidos en el{' '}
            <strong className="text-foreground">Código Hacendario para el Municipio de Coatzacoalcos del Estado de Veracruz</strong>{' '}
            y la correspondiente <strong className="text-foreground">Ley de Ingresos Municipal</strong> para el ejercicio fiscal vigente.
          </p>

          <div className="grid gap-4 sm:grid-cols-2">
            <div className="rounded-md border border-border p-4 bg-muted/20">
              <h3 className="text-sd font-bold text-foreground flex items-center gap-1.5">
                <FileCheck aria-hidden className="size-4 text-primary" /> Validez Legal de Documentos Electrónicos
              </h3>
              <p className="mt-1 text-sd text-muted-foreground">
                Toda cédula catastral, constancia o certificado emitido en este portal cuenta con sello digital institucional, firma electrónica avanzada de la autoridad catastral y código bidimensional QR verificable públicamente en la dirección oficial de consulta, garantizando su autenticidad e inalterabilidad de conformidad con la <em>Ley de Firma Electrónica Avanzada</em> y la <em>Ley de Catastro del Estado de Veracruz</em>.
              </p>
            </div>

            <div className="rounded-md border border-border p-4 bg-muted/20">
              <h3 className="text-sd font-bold text-foreground flex items-center gap-1.5">
                <Receipt aria-hidden className="size-4 text-primary" /> Recibo Oficial de Ingresos
              </h3>
              <p className="mt-1 text-sd text-muted-foreground">
                Una vez que la pasarela Openpay notifica la recepción exitosa del pago al sistema municipal, se genera el Recibo Oficial de Pago con folio institucional único, el cual queda disponible de forma permanente para descarga en el expediente digital del ciudadano.
              </p>
            </div>
          </div>
        </div>
      </SeccionInformativa>

      {/* 5. Políticas de Cancelación, Aclaraciones y Devoluciones */}
      <SeccionInformativa titulo="5. Políticas de Cancelación, Devoluciones y Aclaraciones">
        <div className="rounded-md border border-border bg-card p-5 space-y-3 text-b1 text-muted-foreground">
          <p>
            Por tratarse del pago de contribuciones y derechos fiscales para la prestación de un servicio público, las devoluciones
            o cancelaciones se sujetan a las disposiciones legales aplicables:
          </p>

          <ul className="flex flex-col gap-2 pl-5 list-disc text-sd text-muted-foreground">
            <li>
              <strong className="text-foreground">Cargos Duplicados o Errores de Transacción:</strong> Si derivado de una intermitencia de red se generase un cobro duplicado respecto a una misma orden de pago, el contribuyente podrá solicitar la aclaración correspondiente dentro de los <strong>30 días naturales</strong> siguientes a la fecha del cargo, presentando el comprobante bancario ante la Tesorería Municipal o mediante el correo <a href="mailto:catastro@pakofx.online" className="text-primary underline">catastro@pakofx.online</a>.
            </li>
            <li>
              <strong className="text-foreground">Trámites Emitidos:</strong> No procederá la devolución de derechos una vez que el documento solicitado (cédula catastral, certificado o constancia) haya sido generado y suscrito digitalmente por la autoridad catastral.
            </li>
            <li>
              <strong className="text-foreground">Rechazo de Documentación Faltante:</strong> En caso de que la solicitud sea rechazada por inconsistencias o falsedad en la documentación remitida, la orden quedará sujeta al desahogo de observaciones por parte del solicitante dentro de los plazos reglamentarios.
            </li>
          </ul>
        </div>
      </SeccionInformativa>

      {/* 6. Obligaciones y Responsabilidades del Usuario */}
      <SeccionInformativa titulo="6. Obligaciones de los Usuarios y Uso Legítimo del Sistema">
        <div className="space-y-3 text-b1 text-muted-foreground">
          <p>Al hacer uso de este portal, el usuario se compromete expresamente a:</p>
          <ul className="flex flex-col gap-1.5 pl-5 list-disc text-sd text-muted-foreground">
            <li>Proporcionar información fidedigna, completa y actualizada en el registro de cuentas y la presentación de solicitudes catastrales.</li>
            <li>Custodiar debidamente sus credenciales de acceso (usuario, contraseña y llave de autenticación de dos factores TOTP), asumiendo la plena responsabilidad de cualquier acto, trámite o solicitud efectuada bajo su sesión autenticada.</li>
            <li>No realizar ingeniería inversa, escaneos de vulnerabilidades, ataques de denegación de servicio (DoS/DDoS) ni interferir con la infraestructura del portal o de la pasarela de pagos.</li>
            <li>No adulterar, reproducir ilícitamente ni falsificar sellos digitales, códigos QR ni firmas electrónicas institucionales, conductas que se encuentran tipificadas como delitos por el Código Penal para el Estado de Veracruz.</li>
          </ul>
        </div>
      </SeccionInformativa>

      {/* 7. Continuidad del Servicio y Jurisdicción */}
      <SeccionInformativa titulo="7. Continuidad del Servicio, Modificaciones y Legislación Aplicable">
        <div className="space-y-3 text-b1 text-muted-foreground">
          <p>
            El H. Ayuntamiento procura la disponibilidad continua del servicio las 24 horas del día. No obstante, no se hace
            responsable por fallas temporales debidas a cortes de energía eléctrica, problemas de conectividad de los proveedores
            de internet del usuario, mantenimientos programados o suspensiones en los servicios del Sistema de Pagos Electrónicos
            Interbancarios (SPEI) o de la pasarela financiera Openpay.
          </p>

          <p>
            Para la interpretación y cumplimiento de estos términos y condiciones, las partes se someten a la legislación
            vigente en el Estado de Veracruz de Ignacio de la Llave y a la competencia de los tribunales correspondientes del
            Distrito Judicial de Coatzacoalcos, renunciando a cualquier otro fuero que por razón de domicilio presente o futuro
            pudiera corresponderles.
          </p>

          <div className="flex items-center gap-2 pt-2 text-sd text-foreground font-medium border-t border-border">
            <Calendar aria-hidden className="size-4 text-primary" />
            <span>Última revisión y actualización: <strong>Noviembre de 2026</strong>.</span>
          </div>
        </div>
      </SeccionInformativa>
    </article>
  )
}
