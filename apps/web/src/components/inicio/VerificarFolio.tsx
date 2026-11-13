import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'

// ponytail: formulario nativo GET a /verificar?folio=…; la ruta valida el folio con Zod al existir.
export function VerificarFolio() {
  return (
    <section className="flex flex-wrap items-center justify-between gap-8 rounded-xl bg-secondary p-6 text-secondary-foreground md:p-8">
      <div className="flex max-w-xl flex-col gap-2">
        <h2 className="text-sh0">¿Te entregaron una cédula o constancia?</h2>
        <p>Escanea su código QR o escribe el folio para confirmar que es auténtica y sigue vigente.</p>
      </div>
      <form action="/verificar" method="get" className="flex flex-wrap items-end gap-3">
        <div className="grid gap-2">
          <Label htmlFor="folio">Folio del documento</Label>
          <Input id="folio" name="folio" required placeholder="CED-2026-000123" className="w-64 bg-background font-mono" />
        </div>
        <Button type="submit">Verificar</Button>
      </form>
    </section>
  )
}
