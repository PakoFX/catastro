import { expect, test } from 'bun:test'

import { curpDelTexto, datosDelFrente, nombreDelTexto } from './frenteIne'

// Textos como los devuelve el OCR de una credencial de prueba (CURP inventadas con su dígito verificador correcto).
const FRENTE = `MÉXICO INSTITUTO NACIONAL ELECTORAL
CREDENCIAL PARA VOTAR
NOMBRE SEXO M
PÉREZ
GARCÍA
ANA LUCÍA
DOMICILIO
C HIDALGO 214
CLAVE DE ELECTOR PRGRAN90010130M100
CURP PEGA9OO101MVZRRNO5 AÑO DE REGISTRO 2010 01
FECHA DE NACIMIENTO 01/01/1990`

test('DIO-8 · RF-DOC-03 · del frente se leen la CURP y el nombre en el orden del INE', () => {
  expect(datosDelFrente(FRENTE)).toEqual({ curp: 'PEGA900101MVZRRN05', nombre: 'PEREZ GARCIA ANA LUCIA' })
})

test('DIO-8 · la CURP se corrige por posición y la confirma el dígito verificador', () => {
  // El OCR confunde O con 0 e I con 1, y a veces mete un carácter de más.
  expect(curpDelTexto('CURP: XAXAOOO1L01HVZXXX00')).toBe('XAXA000101HVZXXX00')
  expect(curpDelTexto('CURP XAXA0OO1O1HVZXXX00')).toBe('XAXA000101HVZXXX00')
  // Se parece a una CURP pero el verificador no cuadra: no se propone nada.
  expect(curpDelTexto('CURP PEGA900101MVZRRN09')).toBeNull()
  expect(curpDelTexto('CLAVE DE ELECTOR PRGRAN90010130M100')).toBeNull()
})

test('DIO-8 · el nombre puede venir en el renglón de la etiqueta y se corta en la siguiente', () => {
  expect(nombreDelTexto('Nombre: DEMO CIU\nCURP: XAXA000101HVZXXX00')).toBe('DEMO CIU')
  expect(nombreDelTexto('NOMBRE\nMUÑOZ | FECHA DE NACIMIENTO\nDE LA CRUZ\nJOSÉ\nDOMICILIO')).toBe('MUÑOZ DE LA CRUZ JOSE')
  expect(nombreDelTexto('CREDENCIAL PARA VOTAR')).toBeNull()
})
