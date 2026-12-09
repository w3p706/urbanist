/** Shared labels for ArchiMate viewpoints (category grouping and the purpose/content classification). */
export const VIEWPOINT_CATEGORIES: Record<string, string> = {
  Basic: 'Basis',
  Motivation: 'Motivation',
  Strategy: 'Strategie',
  ImplementationMigration: 'Umsetzung und Migration',
  Custom: 'Viewpoints des Mandanten',
}

export const VIEWPOINT_PURPOSES: Record<string, string> = {
  Designing: 'Entwerfen',
  Deciding: 'Entscheiden',
  Informing: 'Informieren',
}

export const VIEWPOINT_CONTENTS: Record<string, string> = {
  Details: 'Details',
  Coherence: 'Zusammenhänge',
  Overview: 'Übersicht',
}
