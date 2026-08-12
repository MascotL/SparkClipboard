import test from 'node:test'
import assert from 'node:assert/strict'
import {
  createCharacterLayoutRows,
  createCharacterLayoutUnits
} from './character-layout.js'

const item = (value) => ({ value })
const block = (value, rows, columns) => ({
  type: 'block',
  rows,
  columns,
  items: [...value].map(item)
})
const ordinary = (value) => ({ type: 'item', item: item(value) })
const printRows = (rows) => rows.map((row) => row.map((cell) => cell?.value ?? '·').join(''))

test('keeps 3x3 blocks intact at 6, 7, 8 and 9 columns', () => {
  const threeByThree = block('123456789', 3, 3)

  assert.deepEqual(printRows(createCharacterLayoutRows([
    threeByThree,
    threeByThree,
    ordinary('a')
  ], 6)), ['123123', '456456', '789789', 'a·····'])

  assert.deepEqual(printRows(createCharacterLayoutRows([
    threeByThree,
    threeByThree,
    ordinary('a')
  ], 7)), ['123123·', '456456·', '789789·', 'a······'])

  assert.deepEqual(printRows(createCharacterLayoutRows([
    threeByThree,
    threeByThree,
    ordinary('a')
  ], 8)), ['123123··', '456456··', '789789··', 'a·······'])

  assert.deepEqual(printRows(createCharacterLayoutRows([
    threeByThree,
    threeByThree,
    ordinary('a')
  ], 9)), ['123123···', '456456···', '789789···', 'a········'])
})

test('allows ordinary items to use the right side of a 2x2 block', () => {
  assert.deepEqual(printRows(createCharacterLayoutRows([
    block('abcd', 2, 2),
    ordinary('x')
  ], 6)), ['abx···', 'cd····'])
})

test('layout config groups all block members and leaves remaining items ordinary', () => {
  const items = ['┌', '┬', '┐', '├', '┼', '┤', '└', '┴', '┘', '─'].map(item)
  const units = createCharacterLayoutUnits(items, {
    blocks: [{
      value: 'light-box-3x3',
      rows: 3,
      columns: 3,
      items: ['┌', '┬', '┐', '├', '┼', '┤', '└', '┴', '┘']
    }]
  })

  assert.equal(units[0].type, 'block')
  assert.equal(units[0].items.length, 9)
  assert.equal(units[1].type, 'item')
  assert.equal(units[1].item.value, '─')
})
