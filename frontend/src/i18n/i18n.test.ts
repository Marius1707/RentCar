import { readdirSync, readFileSync, statSync } from 'node:fs'
import { join } from 'node:path'
import ro from './ro'
import en from './en'
import ru from './ru'
import schema from '../../openapi/rentcar.json'

type Tree = { [key: string]: string | Tree }

function has(tree: Tree, key: string): boolean {
  let node: string | Tree | undefined = tree
  for (const part of key.split('.')) {
    if (typeof node !== 'object' || node === null) return false
    node = node[part]
  }
  return typeof node === 'string'
}

function sourceFiles(dir: string): string[] {
  return readdirSync(dir).flatMap((name) => {
    const path = join(dir, name)
    if (statSync(path).isDirectory()) return sourceFiles(path)
    return /\.tsx?$/.test(name) && !/\.test\.tsx?$/.test(name) ? [path] : []
  })
}

const dictionaries = { ro, en, ru } as unknown as Record<string, Tree>

describe('translations', () => {
  it('every literal t("…") key used in the code exists in ro, en and ru', () => {
    const keys = new Set<string>()
    for (const file of sourceFiles(join(import.meta.dirname, '..'))) {
      for (const match of readFileSync(file, 'utf8').matchAll(/\bt\(\s*'([a-zA-Z0-9_.]+)'/g)) keys.add(match[1])
    }
    expect(keys.size).toBeGreaterThan(100)
    for (const [language, dictionary] of Object.entries(dictionaries)) {
      const missing = [...keys].filter((k) => !has(dictionary, k))
      expect(missing, `missing in ${language}`).toEqual([])
    }
  })

  it('has a label for every value of the API enums shown in the UI', () => {
    const schemas = (schema as { components: { schemas: Record<string, { enum?: string[] }> } }).components.schemas
    const enums: Record<string, string> = {
      BookingStatus: 'status',
      RentalContractStatus: 'contractStatus',
      VehicleClass: 'vehicleClass',
      FuelType: 'fuel',
      Transmission: 'transmission',
      ExtraType: 'extra',
      VehicleZone: 'zone',
      DamageType: 'damageType',
      VehicleComponent: 'component',
      PaymentMethod: 'paymentMethod',
      PaymentStatus: 'paymentStatus',
      DepositStatus: 'depositStatus',
      RefundStatus: 'refundStatus',
      InvoiceType: 'invoiceType',
      BookingChargeKind: 'chargeKind',
      LoyaltyTier: 'tier',
      AddendumStatus: 'addendumStatus',
      AddendumKind: 'addendumKind',
      SignatureMethod: 'signatureMethod',
      ChecklistResult: 'checklistResult',
      InspectionKind: 'inspection.kind',
      InspectionStatus: 'inspection.status',
      VerificationStatus: 'profile.verificationStatus',
      ConsentType: 'profile.consentType',
      UserRole: 'roles',
      VehicleStatus: 'op.vehicleStatus',
      VehicleDocumentType: 'op.documentType',
      VehicleTransition: 'op.transition',
      DamageCaseStatus: 'op.takeBack.caseStatusName',
      WorkOrderKind: 'op.workOrderKind',
      WorkOrderStatus: 'op.workOrderStatus',
      WorkOrderStep: 'mech.orders.step',
      DueStatus: 'mech.maintenance.dueStatus',
      PartnerStatus: 'adm.partners.status',
      DeliveryStatus: 'adm.system.deliveryStatus',
      PrivacyRequestKind: 'adm.system.privacyKindName',
      PrivacyRequestStatus: 'adm.system.privacyStatus',
      DayOfWeek: 'op.company.dayName',
      Granularity: 'op.reports.granularityName',
      RevenueGrouping: 'op.reports.groupName',
    }
    for (const [name, prefix] of Object.entries(enums)) {
      const values = schemas[name]?.enum ?? []
      expect(values.length, `${name} has values in the OpenAPI document`).toBeGreaterThan(0)
      for (const [language, dictionary] of Object.entries(dictionaries)) {
        const missing = values.filter((v) => !has(dictionary, `${prefix}.${v}`))
        expect(missing, `${name} labels missing in ${language}`).toEqual([])
      }
    }
  })
})
