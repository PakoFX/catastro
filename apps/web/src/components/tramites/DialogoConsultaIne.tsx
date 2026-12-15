import { zodResolver } from '@hookform/resolvers/zod'
import { useRef, useState } from 'react'
import { useForm } from 'react-hook-form'
import { toast } from 'sonner'

import { Campo } from '@/components/acceso/Campo'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Form } from '@/components/ui/form'
import { getArchivoDocumentoUrl, useConsultarIne } from '@/lib/api/endpoints/tramites/tramites'
import { aplicarErrorApi } from '@/lib/formulario'
import { esquemaConsultaIne, RESULTADOS_INE, type DatosConsultaIne } from '@/lib/ine'

const VACIO: DatosConsultaIne = { cic: '', identificador_ciudadano: '', curp: '', nombre: '' }
const A_MANO = 'Escribe los números que están atrás de la credencial.'
const LECTURA = {
  leyendo: 'Buscando el código QR en la foto…',
  leido: 'Números leídos del código QR. Compáralos con la credencial.',
  sin_qr: `No encontramos el código QR en la foto. ${A_MANO}`,
  pdf: `El código QR solo se lee de una foto. ${A_MANO}`,
}
const FRENTE = {
  leyendo: 'Leyendo la CURP y el nombre del frente…',
  leido: 'CURP y nombre leídos del frente. La lectura puede equivocarse: compáralos con la credencial.',
  parcial: 'Solo se leyó parte del frente: compara lo leído con la credencial y completa lo que falta.',
  sin_datos: 'No pudimos leer el frente. Escribe la CURP y el nombre como aparecen en la credencial.',
  pdf: 'El frente solo se lee de una foto. Escribe la CURP y el nombre como aparecen en la credencial.',
}

/**
 * DIO-8: pide los números del reverso (los lee del QR) y la CURP y el nombre del frente (los lee con OCR); el Gestor
 * los compara con la credencial antes de preguntar la vigencia y compararlos con la cuenta.
 */
export function DialogoConsultaIne({
  folio,
  documento,
  simulado,
  disabled,
  onConsultada,
}: {
  folio: string
  documento: { id: number; mime: string }
  simulado: boolean
  disabled: boolean
  onConsultada: () => Promise<unknown>
}) {
  const [abierto, setAbierto] = useState(false)
  const [lectura, setLectura] = useState<keyof typeof LECTURA>('leyendo')
  const [frente, setFrente] = useState<keyof typeof FRENTE>('leyendo')
  // Cada apertura es una lectura nueva: lo que llegue de una anterior se ignora.
  const vez = useRef(0)
  const consultar = useConsultarIne()
  const form = useForm({ resolver: zodResolver(esquemaConsultaIne), mode: 'onTouched', defaultValues: VACIO })

  async function leer() {
    const esta = ++vez.current
    if (!documento.mime.startsWith('image/')) {
      setLectura('pdf')
      setFrente('pdf')
      return
    }
    setLectura('leyendo')
    setFrente('leyendo')
    let foto: Blob
    try {
      const r = await fetch(getArchivoDocumentoUrl(folio, documento.id))
      if (!r.ok) throw new Error(String(r.status))
      foto = await r.blob()
    } catch {
      setLectura('sin_qr')
      setFrente('sin_datos')
      return
    }
    // Los lectores pesan (el QR cerca de 1 MB; el OCR unos 6 MB con el idioma): se bajan solo al abrir este diálogo.
    // Si el Gestor ya empezó a escribir, se respeta lo suyo.
    await Promise.all([
      import('@/lib/leerQrIne')
        .then(({ leerQrIne }) => leerQrIne(foto))
        .catch(() => null)
        .then((numeros) => {
          if (esta !== vez.current) return
          if (numeros && !form.getValues('cic') && !form.getValues('identificador_ciudadano')) {
            form.setValue('cic', numeros.cic)
            form.setValue('identificador_ciudadano', numeros.identificador_ciudadano)
          }
          setLectura(numeros ? 'leido' : 'sin_qr')
        }),
      import('@/lib/leerFrenteIne')
        .then(({ leerFrenteIne }) => leerFrenteIne(foto))
        .catch(() => ({ curp: null, nombre: null }))
        .then((datos) => {
          if (esta !== vez.current) return
          if (datos.curp && !form.getValues('curp')) form.setValue('curp', datos.curp)
          if (datos.nombre && !form.getValues('nombre')) form.setValue('nombre', datos.nombre)
          setFrente(datos.curp && datos.nombre ? 'leido' : datos.curp || datos.nombre ? 'parcial' : 'sin_datos')
        }),
    ])
  }

  function cambiar(abrir: boolean) {
    setAbierto(abrir)
    form.reset(VACIO)
    if (abrir) void leer()
    else vez.current++
  }

  async function enviar(data: DatosConsultaIne) {
    try {
      const { data: c } = await consultar.mutateAsync({ folio, id: documento.id, data })
      await onConsultada()
      cambiar(false)
      toast.success(`INE: ${(RESULTADOS_INE[c.resultado]?.etiqueta ?? c.resultado).toLowerCase()}${c.simulada ? ' (simulador)' : ''}`)
    } catch (e) {
      aplicarErrorApi(form, e)
    }
  }

  return (
    <Dialog open={abierto} onOpenChange={cambiar}>
      <DialogTrigger asChild>
        <Button variant="outline" disabled={disabled}>
          Comprobar INE
        </Button>
      </DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Comprobar la INE</DialogTitle>
          <DialogDescription>
            {simulado
              ? 'La vigencia la responde un simulador, no el INE: usa números de prueba, no los de una credencial real.'
              : 'Se pregunta si sigue vigente y se compara con la cuenta. Estos datos no se guardan.'}
          </DialogDescription>
        </DialogHeader>
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
            <a href={getArchivoDocumentoUrl(folio, documento.id)} target="_blank" rel="noreferrer" className="self-start text-sd font-semibold text-primary underline">
              Ver la credencial<span className="sr-only"> (se abre en otra pestaña)</span>
            </a>
            <p role="status" className="min-h-10 text-sd text-muted-foreground">
              {LECTURA[lectura]}
            </p>
            <Campo control={form.control} name="cic" etiqueta="CIC" inputMode="numeric" autoComplete="off" maxLength={9} />
            <Campo control={form.control} name="identificador_ciudadano" etiqueta="Identificador del ciudadano" inputMode="numeric" autoComplete="off" maxLength={9} />
            <p role="status" className="min-h-10 text-sd text-muted-foreground">
              {FRENTE[frente]}
            </p>
            <Campo control={form.control} name="curp" etiqueta="CURP del frente" autoComplete="off" maxLength={18} />
            <Campo control={form.control} name="nombre" etiqueta="Nombre completo del frente" autoComplete="off" />
            <ErrorFormulario enDialogo mensaje={form.formState.errors.root?.message} />
            <DialogFooter>
              <Button type="button" variant="outline" onClick={() => cambiar(false)}>
                Cancelar
              </Button>
              <Button type="submit" disabled={form.formState.isSubmitting}>
                Comprobar
              </Button>
            </DialogFooter>
          </form>
        </Form>
      </DialogContent>
    </Dialog>
  )
}
