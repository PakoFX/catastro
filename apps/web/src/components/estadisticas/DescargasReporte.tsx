import { Download, FileText } from 'lucide-react'

import { Button } from '@/components/ui/button'

export function DescargasReporte({ csv, pdf }: { csv: string; pdf: string }) {
  return (
    <>
      <Button variant="outline" asChild>
        <a href={csv} download>
          <Download aria-hidden /> Descargar CSV
        </a>
      </Button>
      <Button variant="outline" asChild>
        <a href={pdf} target="_blank" rel="noreferrer">
          <FileText aria-hidden /> Descargar PDF<span className="sr-only"> (se abre en otra pestaña)</span>
        </a>
      </Button>
    </>
  )
}
