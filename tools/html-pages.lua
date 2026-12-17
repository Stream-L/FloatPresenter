local function is_slide(block)
  return block.t == 'Div' and
    (block.attributes.slide ~= nil or block.attributes['data-slide'] ~= nil
      or block.classes:includes('slide'))
end

local function find_slides(blocks, pages)
  for _, block in ipairs(blocks) do
    if is_slide(block) then
      pages:insert(block.content)
    elseif block.t == 'Div' then
      find_slides(block.content, pages)
    end
  end
end

function Pandoc(doc)
  local pages = pandoc.List()
  find_slides(doc.blocks, pages)
  if #pages == 0 then
    return doc
  end

  local blocks = pandoc.List()
  for _, page in ipairs(pages) do
    blocks:insert(pandoc.RawBlock('docbook', '<presentation-page>'))
    blocks:insert(pandoc.RawBlock('docbook', pandoc.write(pandoc.Pandoc(page), 'docbook5')))
    blocks:insert(pandoc.RawBlock('docbook', '</presentation-page>'))
  end
  return pandoc.Pandoc(blocks)
end