import { useState } from 'react'

import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { interpretarError } from '@/lib/api/cliente'
import { useFijarPermisos } from '@/lib/api/endpoints/administracion/administracion'

type Permiso = { permiso: string; descripcion: string }

// Mismas reglas que catastro_core::administracion::cambio_permisos; la API manda.
const PROHIBIDOS: Record<string, RegExp> = {
  ADM: /^(tramite|cedula|movimiento|controversia):/,
  GES: /^(pago:conciliar|recibo:cancelar|movimiento:autorizar|cedula:firmar|controversia:resolver):/,
  CAJ: /^(movimiento:autorizar|cedula:firmar|controversia:resolver):/,
  AUT: /^(movimiento:autorizar:todos$|cedula:firmar:|controversia:resolver:|pago:conciliar:|recibo:cancelar:)/,
  DIR: /^(movimiento:autorizar:alta$|pago:conciliar:|recibo:cancelar:)/,
}
const FIJOS_ADM = ['usuario:administrar:todos']

/** RF-ADM-01: marca los permisos de un rol. Lo desmarcado se quita al guardar. */
export function DialogoPermisos({
  rol,
  base,
  nombre,
  actuales,
  catalogo,
  onHecho,
}: {
  rol: string
  /** Rol de sistema del que parte; decide qué permisos no recibe (separación de funciones). */
  base: string
  nombre: string
  actuales: string[]
  catalogo: Permiso[]
  onHecho: () => void
}) {
  const [abierto, setAbierto] = useState(false)
  const [marcados, setMarcados] = useState(new Set(actuales))
  const [error, setError] = useState<string>()
  const fijar = useFijarPermisos()
  const recurso = (p: Permiso) => p.permiso.split(':')[0]
  const grupos = [...new Set(catalogo.map(recurso))].map((r) => [r, catalogo.filter((p) => recurso(p) === r)] as const)

  function alternar(p: string, si: boolean) {
    const s = new Set(marcados)
    if (si) s.add(p)
    else s.delete(p)
    setMarcados(s)
  }

  async function guardar() {
    try {
      await fijar.mutateAsync({ clave: rol, data: { permisos: [...marcados] } })
    } catch (e) {
      setError(interpretarError(e).message)
      return
    }
    setAbierto(false)
    onHecho()
  }

  return (
    <Dialog
      open={abierto}
      onOpenChange={(a) => {
        setAbierto(a)
        if (a) (setMarcados(new Set(actuales)), setError(undefined))
      }}
    >
      <DialogTrigger asChild>
        <Button variant="outline">Editar permisos</Button>
      </DialogTrigger>
      <DialogContent className="max-h-[90dvh] overflow-y-auto sm:max-w-2xl">
        <DialogHeader>
          <DialogTitle>Permisos de {nombre}</DialogTitle>
          <DialogDescription>
            Aplica de inmediato a todas las cuentas con este rol.
            {PROHIBIDOS[base] && ' Los permisos en gris no van con esta base (separación de funciones).'}
            {rol === 'ADM' && ' El administrador conserva la administración de usuarios.'}
          </DialogDescription>
        </DialogHeader>
        <ErrorFormulario mensaje={error} />
        <div className="flex flex-col gap-4">
          {grupos.map(([nombreRecurso, permisos]) => (
            <fieldset key={nombreRecurso} className="flex flex-col gap-2">
              <legend className="mb-1 font-semibold capitalize">{nombreRecurso}</legend>
              {permisos.map(({ permiso, descripcion }) => {
                const bloqueado = !!PROHIBIDOS[base]?.test(permiso) || (rol === 'ADM' && FIJOS_ADM.includes(permiso))
                return (
                  <label key={permiso} className="flex items-start gap-3 has-disabled:opacity-60">
                    <input
                      type="checkbox"
                      className="mt-1 size-5 shrink-0 accent-primary"
                      checked={marcados.has(permiso)}
                      disabled={bloqueado}
                      onChange={(e) => alternar(permiso, e.target.checked)}
                    />
                    <span className="flex flex-col">
                      <code className="font-mono text-sd text-primary">{permiso}</code>
                      <span className="text-sd text-muted-foreground">{descripcion}</span>
                    </span>
                  </label>
                )
              })}
            </fieldset>
          ))}
        </div>
        <DialogFooter>
          <Button type="button" variant="outline" onClick={() => setAbierto(false)}>
            Cancelar
          </Button>
          <Button onClick={guardar} disabled={fijar.isPending}>
            Guardar permisos
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
