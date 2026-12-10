import { useQuery } from '@tanstack/react-query'
import { useId, useState } from 'react'

import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { getDetalleUsuarioQueryOptions, getListarUsuariosQueryOptions } from '@/lib/api/endpoints/administracion/administracion'

/**
 * MIG-7 (#240): elegir a quién se le ve la actividad. Busca con `GET /usuarios?q=` (desde 3 letras) y, al elegir un
 * correo de la lista, filtra la bitácora por ese usuario.
 */
export function FiltroUsuario({ onCambiar }: { onCambiar: (usuario?: number) => void }) {
  const id = useId()
  const [texto, setTexto] = useState('')
  const q = texto.trim()
  const lista = useQuery({ ...getListarUsuariosQueryOptions({ q, por_pagina: 8 }), enabled: q.length >= 3 })
  const usuarios = lista.data?.data.elementos ?? []
  return (
    <div className="grid w-full min-w-0 gap-1.5 sm:w-72">
      <Label htmlFor={id}>Usuario</Label>
      <Input
        id={id}
        type="search"
        list={`${id}-opciones`}
        value={texto}
        placeholder="Correo o nombre"
        onChange={(e) => {
          const elegido = usuarios.find((u) => u.correo === e.target.value)
          if (elegido) {
            onCambiar(elegido.id)
            setTexto('')
          } else setTexto(e.target.value)
        }}
      />
      <datalist id={`${id}-opciones`}>
        {usuarios.map((u) => (
          <option key={u.id} value={u.correo}>
            {u.nombre}
          </option>
        ))}
      </datalist>
    </div>
  )
}

/** El filtro activo, con su botón para quitarlo. Reserva su renglón aunque no haya filtro (cero brincos). */
export function AvisoUsuario({ usuario, onQuitar }: { usuario?: number; onQuitar: () => void }) {
  // El Director lee la bitácora pero no administra usuarios: sin el detalle, se muestra el número.
  const detalle = useQuery({ ...getDetalleUsuarioQueryOptions(usuario ?? 0), enabled: !!usuario, retry: false })
  const correo = detalle.data?.data.usuario.correo
  return (
    <div className="flex min-h-9 flex-wrap items-center gap-3" aria-live="polite">
      {usuario && (
        <>
          <p className="text-b1">
            Actividad {correo ? 'de ' : 'del '}
            <span className="font-semibold">{correo ?? `usuario #${usuario}`}</span>
          </p>
          <Button variant="outline" size="sm" onClick={onQuitar}>
            Quitar filtro
          </Button>
        </>
      )}
    </div>
  )
}
