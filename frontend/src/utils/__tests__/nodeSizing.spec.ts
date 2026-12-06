import { describe, expect, it } from 'vitest'
import { ELEMENT_TYPE_META, type ElementType } from '@/types/models'
import {
  FREE_SHAPE_SIZE_STEP,
  NODE_GRID_STEP,
  nodeSizeStepFor,
  snapNodeSize,
  usesFreeShapeSizeStep,
} from '@/utils/nodeSizing'

describe('usesFreeShapeSizeStep', () => {
  it('applies to free block shapes', () => {
    expect(usesFreeShapeSizeStep('ArchiMate_ApplicationComponent')).toBe(true)
    expect(usesFreeShapeSizeStep('UML_Class')).toBe(true)
    expect(usesFreeShapeSizeStep('UML_Package')).toBe(true)
    expect(usesFreeShapeSizeStep('BPMN_Task')).toBe(true)
    expect(usesFreeShapeSizeStep('BPMN_SubProcess')).toBe(true)
  })

  it('excludes sequence diagram elements, compact symbols and swimlanes', () => {
    expect(usesFreeShapeSizeStep('UML_Lifeline')).toBe(false)
    expect(usesFreeShapeSizeStep('UML_ExecutionSpecification')).toBe(false)
    expect(usesFreeShapeSizeStep('UML_CombinedFragment')).toBe(false)
    expect(usesFreeShapeSizeStep('UML_InitialNode')).toBe(false)
    expect(usesFreeShapeSizeStep('UML_Actor')).toBe(false)
    expect(usesFreeShapeSizeStep('BPMN_StartEvent')).toBe(false)
    expect(usesFreeShapeSizeStep('BPMN_ExclusiveGateway')).toBe(false)
    expect(usesFreeShapeSizeStep('BPMN_Pool')).toBe(false)
    expect(usesFreeShapeSizeStep('BPMN_Lane')).toBe(false)
    expect(usesFreeShapeSizeStep(undefined)).toBe(false)
  })

  it('picks the matching step', () => {
    expect(nodeSizeStepFor('UML_Class')).toBe(FREE_SHAPE_SIZE_STEP)
    expect(nodeSizeStepFor('UML_Lifeline')).toBe(NODE_GRID_STEP)
  })

  it('gives every free shape default sizes on the 20px step so centres land on the grid', () => {
    const offenders = (Object.keys(ELEMENT_TYPE_META) as ElementType[])
      .filter(usesFreeShapeSizeStep)
      .filter((type) => {
        const meta = ELEMENT_TYPE_META[type]
        return meta.defaultWidth % FREE_SHAPE_SIZE_STEP !== 0 || meta.defaultHeight % FREE_SHAPE_SIZE_STEP !== 0
      })
    expect(offenders).toEqual([])
  })
})

describe('snapNodeSize', () => {
  it('rounds to the step', () => {
    expect(snapNodeSize(98, 70, 20)).toBe(100)
    expect(snapNodeSize(229, 70, 20)).toBe(220)
    expect(snapNodeSize(231, 70, 20)).toBe(240)
    expect(snapNodeSize(104, 70, 10)).toBe(100)
  })

  it('never goes below the minimum rounded up to the step', () => {
    expect(snapNodeSize(10, 70, 20)).toBe(80)
    expect(snapNodeSize(10, 150, 10)).toBe(150)
  })
})
