import { describe, expect, it } from 'vitest'
import type { TenantDashboardDto } from '@/types/models'
import { buildDashboardCsv, dashboardCsvFileName } from '../dashboardExport'

function dashboard(): TenantDashboardDto {
  return {
    generatedAt: '2027-01-15T08:00:00Z',
    filter: { scope: 'team', teamId: 't1', projectId: null, plateauId: null },
    workspaceCount: 2,
    teams: [{ id: 't1', name: 'Finanz; IT' }],
    workspaces: [],
    plateaus: [],
    portfolio: {
      totalApplications: 3,
      time: { invest: 1, migrate: 1, sustain: 0, retire: 1, unclassified: 0 },
      costs: [
        { currencyCode: 'CHF', totalCost: 1200000.4, costAtRisk: 300000, applicationsWithCost: 2 },
        { currencyCode: 'EUR', totalCost: 50000, costAtRisk: 0, applicationsWithCost: 1 },
      ],
      uncoveredCapabilities: 0,
      redundantCapabilities: 0,
      inTarget: 0,
      transition: 0,
      outOfTarget: 0,
      noTargetStatus: 3,
      applicationsNeedingMaintenance: 0,
      applications: [],
    },
    transformation: {
      syncPoints: { total: 0, overdue: 0, open: 0, criteriaTotal: 0, criteriaFulfilled: 0 },
      successions: { replaced: 0, withoutSuccessor: 0, openSuccession: 0, gaps: 0, incompleteDates: 0 },
      exceptions: { open: 0, expired: 0, expiringSoon: 0 },
    },
    risk: {
      spofCount: 0,
      spofWithSlaCount: 0,
      slaDowntimeBudgetHours: 0,
      techSupportExpired: 0,
      techSupportExpiringSoon: 0,
      consistencyErrors: 0,
      consistencyWarnings: 0,
      rules: [],
    },
    governance: {
      totalEntities: 0, averageQuality: 0, qualityLight: 'none', good: 0, needsAttention: 0, critical: 0,
      missingOwner: 0, inactiveOwner: 0, overdueReviews: 0, emptyViews: 0, notApprovedViews: 0,
    },
    workspaceHealth: [
      {
        projectId: 'p1', name: 'Kern "ERP"', teamName: 'Finanz', applicationCount: 3, entityCount: 10, averageQuality: 72,
        portfolio: 'red', transformation: 'yellow', risk: 'green', governance: 'none', errors: 2, warnings: 1, counts: {},
      },
    ],
    findings: [
      {
        category: 'governance', severity: 'Error', code: 'INACTIVE_OWNER', message: 'Owner ohne Zugriff; bitte prüfen',
        projectId: 'p1', projectName: 'Kern "ERP"', elementId: 'e1', elementTitle: 'CRM', drilldown: 'quality/ownership?issue=INACTIVE_OWNER',
      },
    ],
    actions: [],
  }
}

describe('buildDashboardCsv', () => {
  const csv = buildDashboardCsv(dashboard())
  const lines = csv.replace('﻿', '').split('\r\n')

  it('starts with a BOM, date and scope', () => {
    expect(csv.startsWith('﻿')).toBe(true)
    expect(lines[0]).toBe('Mandanten-Übersicht')
    expect(lines).toContain('Bereich;"Abteilung Finanz; IT"')
    expect(lines).toContain('Basierend auf;2 Workspaces')
  })

  it('lists workspaces with traffic lights and escapes quotes', () => {
    expect(lines).toContain('"Kern ""ERP""";Finanz;3;10;72;Handlungsbedarf;Beobachten;In Ordnung;Keine Daten;2;1')
  })

  it('keeps currencies apart', () => {
    expect(lines).toContain('CHF;1200000;300000;2')
    expect(lines).toContain('EUR;50000;0;1')
  })

  it('exports findings with their workspace', () => {
    expect(lines).toContain('Kritisch;Qualität;"Kern ""ERP""";CRM;INACTIVE_OWNER;"Owner ohne Zugriff; bitte prüfen"')
  })
})

describe('dashboardCsvFileName', () => {
  it('is dated and file-system safe', () => {
    const name = dashboardCsvFileName(dashboard(), new Date('2027-01-15T10:00:00Z'))
    expect(name).toMatch(/^mandanten-uebersicht-.+-2027-01-15\.csv$/)
    expect(name).not.toMatch(/[;/\\ ]/)
  })
})
