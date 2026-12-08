import { shallowRef } from 'vue'

/**
 * The export menu lives in the page header (PF-03), the matrix on the overview: the overview registers what the header
 * needs to export the matrix as PNG or PDF, and removes it when it is left.
 */
export interface MatrixExportSource {
  getSvgElement: () => SVGSVGElement | null
  getLegendItems: () => Array<{ label: string; color: string }>
  sizeLabel: () => string
  colorLabel: () => string
  classifiedCount: () => number
  unclassifiedCount: () => number
}

export interface CapabilityExportSource {
  kind: 'heatmap' | 'matrix'
  exportImage: (format: 'png' | 'pdf') => Promise<string>
}

export interface DataExportSource {
  kind: 'map' | 'crud' | 'list' | 'flow'
  label: string
  /** The list has no image export. */
  exportImage?: (format: 'png' | 'pdf') => Promise<string>
  exportCsv: () => string
}

export const dataExportSource = shallowRef<DataExportSource | null>(null)
export const matrixExportSource = shallowRef<MatrixExportSource | null>(null)
export const capabilityExportSource = shallowRef<CapabilityExportSource | null>(null)
