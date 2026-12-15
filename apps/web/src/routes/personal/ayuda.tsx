import { createFileRoute } from '@tanstack/react-router'
import type { ReactNode } from 'react'

import { PreguntaFrecuente } from '@/components/ayuda/PreguntaFrecuente'
import { AnchoPagina } from '@/components/datos/AnchoPagina'
import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { ESTADOS_TRAMITE } from '@/lib/tramites'

export const Route = createFileRoute('/personal/ayuda')({
  head: () => ({ meta: [{ title: 'Ayuda del personal · Backoffice Catastro' }] }),
  component: AyudaPersonal,
})

/**
 * #686: dudas del personal, sacadas de los flujos que el sistema sí tiene (reparto RF-CAS-05, revisión RF-DOC-07,
 * cotejo RF-DOC-06, identidad RF-CTA-05/13, segundo factor RF-CTA-08). La Ayuda del ciudadano saca al Gestor del
 * backoffice y habla de otras cosas.
 */
const SECCIONES: { titulo: string; preguntas: { pregunta: string; respuesta: ReactNode }[] }[] = [
  {
    titulo: 'Casos',
    preguntas: [
      {
        pregunta: '¿Cómo tomo un caso y qué pasa si nadie lo toma?',
        respuesta: (
          <p>
            Cada trámite que llega a revisión o a pagado se reparte solo, en ese momento, al Gestor activo que menos casos
            ha recibido en el mes (en empate, al que lleva más tiempo sin recibir uno), así que no castiga a quien termina
            rápido. Si ves uno libre en la bandeja, pulsa <strong>Tomar</strong> y desde ese momento lo llevas tú.
          </p>
        ),
      },
      {
        pregunta: '¿Puedo revisar documentos de un caso que lleva otro Gestor?',
        respuesta: (
          <p>
            Sí. Revisar un documento no cambia al responsable: el caso lo sigue llevando quien lo tenía. Si el caso está
            libre, al revisar un documento te lo quedas tú. Nadie revisa un trámite que pidió él mismo.
          </p>
        ),
      },
      {
        pregunta: '¿Cómo le paso un caso a un compañero?',
        respuesta: (
          <p>
            Pulsa <strong>Pedir soltar el caso</strong> y escribe el motivo. Lo sigues llevando hasta que el Director decida:
            si lo aprueba, el caso pasa en ese momento al compañero que él elija (o al que elija el sistema); si no, sigue
            contigo y te llega su motivo en los avisos. Así ningún caso se queda sin quién lo atienda.
          </p>
        ),
      },
      {
        pregunta: '¿Qué hago con un caso que me devolvió el Director?',
        respuesta: (
          <p>
            En la bandeja aparece con el motivo de la devolución. Corrige lo que pide (cobros, trazo, cédula o
            constancia) y pulsa <strong>Reenviar a autorización</strong> para que vuelva a esperar su firma.
          </p>
        ),
      },
    ],
  },
  {
    titulo: 'Documentos',
    preguntas: [
      {
        pregunta: '¿Qué es «Cotejar escritura»?',
        respuesta: (
          <p>
            En la cédula catastral y la constancia de no adeudo, la escritura solo se aprueba si nombra al titular del
            trámite. Al aprobarla escribe el nombre tal como aparece en el documento; el sistema lo compara con el
            titular sin tomar en cuenta mayúsculas, acentos ni puntos, y si no coincide no deja aprobarla.
          </p>
        ),
      },
      {
        pregunta: '¿Qué hago si el expediente no avanza o falta un documento?',
        respuesta: (
          <p>
            Usa <strong>Pedir documento</strong> en el caso: el solicitante ve qué falta y por qué, y el trámite espera a
            que lo suba. El recibo de predial no se pide: el sistema ya consulta lo pagado y lo que se debe.
          </p>
        ),
      },
      {
        pregunta: '¿Cuándo rechazo un documento y cuándo el trámite completo?',
        respuesta: (
          <p>
            Rechaza el <strong>documento</strong> cuando se puede corregir (ilegible, incompleto, de otra persona): el
            solicitante lo vuelve a subir y el trámite sigue. Rechaza el <strong>trámite</strong> solo cuando no procede
            de ninguna forma; termina ahí y el solicitante ve el motivo.
          </p>
        ),
      },
    ],
  },
  {
    titulo: 'Estados y plazos',
    preguntas: [
      {
        pregunta: '¿Cómo contesto las consultas de los ciudadanos?',
        respuesta: (
          <p>
            En «Consultas de ciudadanos» están las que atiendes y las libres; también te llegan a la campana y por correo. La de
            un trámite la atiende quien lleva el caso; la general se reparte. Contesta en 2 días hábiles como máximo (pasado eso
            sale «Atrasada»). Es una guía: no pidas datos personales y, si hace falta un trámite, pega el enlace de su pantalla
            (por ejemplo /tramites/cedula). El ciudadano escribe por turnos y hasta 5 veces; ciérrala con una nota cuando quede
            resuelta. Se cierra sola cuando el trámite termina.
          </p>
        ),
      },
      {
        pregunta: '¿Qué significa cada estado y el plazo de 15 días hábiles?',
        respuesta: (
          <div className="space-y-2">
            <p>
              Cada trámite tiene 15 días hábiles desde la solicitud; la bandeja marca los que vencen pronto o ya vencieron.
              Los días inhábiles del catálogo no cuentan.
            </p>
            <p>
              La bandeja va por prioridad. <strong>Urgente</strong>: la cédula o la constancia vencida o con 3 días hábiles o
              menos (también te llega en la campana). <strong>Alta</strong>: ya pasó más de la mitad del plazo, un documento
              espera revisión desde hace 2 días hábiles o más, o un movimiento (alta, fusión, subdivisión, baja o cambio de
              propietario) lleva 10 días hábiles o más. Dentro de cada una va primero el que vence antes. Si prefieres verlos
              por fecha, elige «Más recientes» en «Ordenar por».
            </p>
            <ul className="list-disc space-y-1 pl-5">
              {Object.values(ESTADOS_TRAMITE).map((e) => (
                <li key={e.etiqueta}>
                  <strong>{e.etiqueta}:</strong> {e.ayuda}
                </li>
              ))}
            </ul>
          </div>
        ),
      },
    ],
  },
  {
    titulo: 'Identidades',
    preguntas: [
      {
        pregunta: '¿Cómo valido una identidad?',
        respuesta: (
          <div className="space-y-2">
            <p>
              En <strong>Identidades</strong> abre la cuenta y compara sus documentos con los datos que declaró. Antes, el
              sistema consulta la CURP en <strong>RENAPO</strong>: si no existe o está dada de baja, no se puede validar y
              solo queda pedir corrección. Si el nombre no coincide o RENAPO no respondió, decides tú con los documentos.
            </p>
            <p>
              <strong>Cuenta previa</strong> quiere decir que esa persona ya tiene otra cuenta en el padrón: esta no se
              puede validar. Al decidir, la persona recibe un correo.
            </p>
          </div>
        ),
      },
      {
        pregunta: '¿Dónde quedan las que rechacé o a las que pedí corrección?',
        respuesta: (
          <p>
            La lista muestra al abrirla las que esperan revisión. Para ver las otras, en <strong>Estado</strong> elige{' '}
            <strong>Corrección pedida</strong>, <strong>Rechazadas</strong> o <strong>Todas</strong>; en{' '}
            <strong>Tipo de persona</strong>, física o moral. Para una cuenta en particular, escribe su correo, CURP o RFC y
            presiona Enter.
          </p>
        ),
      },
    ],
  },
  {
    titulo: 'Seguridad',
    preguntas: [
      {
        pregunta: '¿Por qué me pide «Verificación de seguridad»?',
        respuesta: (
          <p>
            Firmar, autorizar, cambiar un rol o cancelar un recibo piden un segundo factor de los últimos 30 minutos. Da tu
            código de la aplicación autenticadora (o tu e.firma) y repite la operación.
          </p>
        ),
      },
    ],
  },
]

function AyudaPersonal() {
  return (
    <AnchoPagina tipo="detalle">
      <EncabezadoPagina titulo="Ayuda del personal" descripcion="Dudas frecuentes al atender casos, revisar documentos y validar identidades." />
      {SECCIONES.map((s, i) => (
        <section key={s.titulo} aria-labelledby={`ayuda-seccion-${i}`} className="flex flex-col gap-3">
          <h2 id={`ayuda-seccion-${i}`} className="text-sh1 font-semibold">
            {s.titulo}
          </h2>
          {s.preguntas.map((p) => (
            <PreguntaFrecuente key={p.pregunta} pregunta={p.pregunta}>
              {p.respuesta}
            </PreguntaFrecuente>
          ))}
        </section>
      ))}
    </AnchoPagina>
  )
}
