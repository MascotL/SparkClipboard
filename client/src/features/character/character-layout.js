const createEmptyRow = (columnCount) => ({
  cells: Array.from({ length: columnCount }, () => null),
  reserved: Array.from({ length: columnCount }, () => false)
})

const ensureRow = (rows, rowIndex, columnCount) => {
  while (rows.length <= rowIndex) {
    rows.push(createEmptyRow(columnCount))
  }

  return rows[rowIndex]
}

const reserveBlockRowTail = (rows, startRow, rowCount, startColumn, columnCount) => {
  for (let rowIndex = startRow; rowIndex < startRow + rowCount; rowIndex += 1) {
    const row = ensureRow(rows, rowIndex, columnCount)
    for (let column = startColumn; column < columnCount; column += 1) {
      if (!row.cells[column]) row.reserved[column] = true
    }
  }
}

export const createCharacterLayoutUnits = (items, layout) => {
  if (!layout?.blocks?.length) {
    return items.map((item) => ({ type: 'item', item }))
  }

  const itemsByValue = new Map(items.map((item) => [item.value, item]))
  const usedValues = new Set()
  const blocks = layout.blocks.flatMap((definition) => {
    const blockItems = definition.items?.map((value) => itemsByValue.get(value)).filter(Boolean) ?? []
    const expectedSize = definition.rows * definition.columns

    if (blockItems.length !== expectedSize || new Set(definition.items).size !== expectedSize) {
      console.warn(`[SparkClipboard] Invalid character layout block: ${definition.value}`)
      return []
    }

    blockItems.forEach((item) => usedValues.add(item.value))
    return [{
      type: 'block',
      value: definition.value,
      label: definition.label,
      rows: definition.rows,
      columns: definition.columns,
      items: blockItems
    }]
  })

  const remainingItems = items
    .filter((item) => !usedValues.has(item.value))
    .map((item) => ({ type: 'item', item }))

  return [...blocks, ...remainingItems]
}

export const filterCharacterLayoutUnits = (units, matches) => units
  ?.flatMap((unit) => {
    if (unit.type === 'block') {
      return unit.items.some(matches) ? [unit] : []
    }

    return matches(unit.item) ? [unit] : []
  }) ?? []

export const createCharacterLayoutRows = (units, columnCount) => {
  const rows = []
  const blocks = units.filter((unit) => unit.type === 'block')
  const ordinaryItems = units.filter((unit) => unit.type === 'item')
  const runs = []

  for (const block of blocks) {
    const currentRun = runs[runs.length - 1]
    const fitsCurrentRun = currentRun &&
      currentRun.rows === block.rows &&
      currentRun.columns === block.columns &&
      currentRun.blocks.length * block.columns + block.columns <= columnCount

    if (fitsCurrentRun) {
      currentRun.blocks.push(block)
    } else {
      runs.push({
        rows: block.rows,
        columns: block.columns,
        blocks: [block]
      })
    }
  }

  let rowOffset = 0
  runs.forEach((run, runIndex) => {
    run.blocks.forEach((block, blockIndex) => {
      const columnOffset = blockIndex * run.columns

      for (let rowIndex = 0; rowIndex < run.rows; rowIndex += 1) {
        const row = ensureRow(rows, rowOffset + rowIndex, columnCount)
        for (let column = 0; column < run.columns; column += 1) {
          row.cells[columnOffset + column] = block.items[rowIndex * run.columns + column]
        }
      }
    })

    const occupiedColumns = run.blocks.length * run.columns
    if (run.columns === 3 && occupiedColumns < columnCount) {
      reserveBlockRowTail(rows, rowOffset, run.rows, occupiedColumns, columnCount)
    }
    rowOffset += run.rows
  })

  for (const unit of ordinaryItems) {

    let placed = false
    for (const row of rows) {
      const column = row.cells.findIndex((item, index) => !item && !row.reserved[index])
      if (column >= 0) {
        row.cells[column] = unit.item
        placed = true
        break
      }
    }

    if (!placed) {
      const row = ensureRow(rows, rows.length, columnCount)
      row.cells[0] = unit.item
    }
  }

  return rows.map(({ cells }) => cells)
}
