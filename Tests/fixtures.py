from reportlab.pdfgen.canvas import Canvas
from openpyxl import Workbook
from docx import Document
from pathlib import Path
Path('fixtures').mkdir(exist_ok=True)
text='OmegaSearch sample invoice 23456'
pdf=Canvas('fixtures/sample.pdf')
pdf.drawString(50,500,text)
pdf.save()
book=Workbook()
book.active['A1']=text
book.save('fixtures/sample.xlsx')
word=Document()
word.add_paragraph(text)
word.save('fixtures/sample.docx')
