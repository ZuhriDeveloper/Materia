package com.materia.pos

import com.materia.pos.data.Customer
import com.materia.pos.data.Product
import com.materia.pos.data.UnitPrice
import com.materia.pos.data.Variant
import java.math.BigDecimal

fun dec(value: String) = BigDecimal(value)

/** Compares amounts by value; BigDecimal.equals also compares the scale. */
fun assertAmount(expected: String, actual: BigDecimal?) {
    if (actual == null || actual.compareTo(BigDecimal(expected)) != 0) {
        throw AssertionError("Expected $expected but was $actual")
    }
}

val semen = Product(
    id = "p-semen", name = "Semen 50kg", sku = "SMN-50", baseUnit = "sak",
    salePrice = dec("65000"), barcode = "899001",
    units = listOf(UnitPrice("sak", dec("65000")), UnitPrice("kg", dec("1400"))),
)

val merah = Variant("v-merah", "Merah", barcode = "899102", effectivePrice = dec("90000"))
val putih = Variant("v-putih", "Putih", barcode = "899101", effectivePrice = dec("80000"))

val cat = Product(
    id = "p-cat", name = "Cat Tembok", sku = "CAT-1", baseUnit = "kaleng",
    salePrice = dec("80000"), barcode = "899100",
    units = listOf(UnitPrice("kaleng", dec("80000")), UnitPrice("dus", dec("450000"))),
    variants = listOf(putih, merah),
)

val budi = Customer(id = "c-budi", name = "Budi", phone = "0812")
