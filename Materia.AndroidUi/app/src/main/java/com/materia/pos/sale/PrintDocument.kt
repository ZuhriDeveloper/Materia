package com.materia.pos.sale

import com.materia.pos.data.StoreLogo
import com.materia.pos.data.StoreProfile
import com.materia.pos.ui.formatQuantity
import com.materia.pos.ui.formatThousands
import java.math.BigDecimal
import java.time.format.DateTimeFormatter
import java.util.Base64

/**
 * A printable page. Layout follows `SaleDocumentPrint.razor` in the web client: a registered
 * customer with delivery gets a Surat Jalan, everyone else an 80 mm receipt.
 */
class PrintDocument private constructor(
    val title: String,
    val html: String,
    val widthMils: Int,
    val heightMils: Int,
) {
    companion object {
        private val DATE_FORMAT = DateTimeFormatter.ofPattern("dd/MM/yyyy HH:mm")

        fun of(sale: CompletedSale, store: StoreProfile?, logo: StoreLogo?): PrintDocument =
            if (sale.isDeliveryNote) {
                PrintDocument("Surat Jalan ${sale.result.referenceNo}", deliveryNote(sale, store), 9_500, 5_500)
            } else {
                PrintDocument(
                    title = "Bon ${sale.result.referenceNo}",
                    html = receipt(sale, store, logo),
                    widthMils = 3_150,
                    // Thermal paper is a roll: long enough for the content, without a page break.
                    heightMils = 6_500 + 550 * sale.cart.lines.size,
                )
            }

        private fun receipt(sale: CompletedSale, store: StoreProfile?, logo: StoreLogo?) = page(
            "@page{margin:3mm} body{font-size:10.5pt}",
            buildString {
                append("<div class=c>")
                logo?.let {
                    val data = Base64.getEncoder().encodeToString(it.bytes)
                    append("<img style='height:14mm' src='data:${it.mediaType.escaped()};base64,$data'>")
                }
                append("<div style='font-size:16pt'><b>${(store?.name ?: "MATERIA").escaped()}</b></div>")
                store?.address?.ifBlank { null }?.let { append("<div>${it.escaped()}</div>") }
                store?.phone?.ifBlank { null }?.let { append("<div>Telp. ${it.escaped()}</div>") }
                append("</div><hr>")
                append("<div>No. : <b>${sale.result.referenceNo.escaped()}</b></div>")
                append("<div>Tgl. : ${DATE_FORMAT.format(sale.issuedAt)}</div>")
                append("<div>Kasir : ${sale.servedBy.escaped()}</div>")
                append("<div>Plg. : ${sale.customerName.escaped()}</div><hr class=d>")
                sale.cart.lines.forEach { line ->
                    append("<div><b>${line.printName}</b></div>")
                    append(
                        row(
                            "&nbsp;${line.quantity.formatQuantity()} ${line.unitName.escaped()} " +
                                "&times; ${line.unitPrice.formatThousands()}",
                            line.total.formatThousands(),
                        ),
                    )
                }
                append("<hr class=d>")
                append(row("Subtotal", sale.cart.subtotal.formatThousands()))
                if (sale.cart.appliedDiscount.signum() > 0) {
                    append(row("Diskon", "-${sale.cart.appliedDiscount.formatThousands()}"))
                }
                if (sale.cart.tax.signum() > 0) append(row("PPN 11%", sale.cart.tax.formatThousands()))
                append("<hr><div style='font-size:14pt'><b>")
                append(row("TOTAL", sale.result.grandTotal.rupiah()))
                append("</b></div><hr>")
                append(row("Metode", sale.cart.paymentMethod.label))
                append(row("Bayar", sale.result.amountPaid.rupiah()))
                append("<b>")
                append(
                    if (sale.result.isCredit) {
                        row("Sisa Piutang", sale.result.outstandingAmount.rupiah())
                    } else {
                        row("Kembali", sale.result.change.rupiah())
                    },
                )
                append("</b><div class=c style='margin-top:4mm'>Terima kasih atas kunjungan<br>dan kepercayaan Anda!</div>")
            },
        )

        private fun deliveryNote(sale: CompletedSale, store: StoreProfile?) = page(
            "@page{margin:5mm} body{font-size:11pt} table{width:100%;border-collapse:collapse}" +
                ".i td,.i th{border:1px solid #000;padding:1mm 1.5mm}",
            buildString {
                append("<div class=c><b style='font-size:16pt'>${(store?.name ?: "MATERIA").escaped()}</b>")
                store?.address?.ifBlank { null }?.let { append(" &middot; ${it.escaped()}") }
                store?.phone?.ifBlank { null }?.let { append(" &middot; Telp. ${it.escaped()}") }
                append("</div><hr><div class=c style='font-size:14pt'><b>SURAT JALAN</b></div>")
                append("<table><tr><td>No. : <b>${sale.result.referenceNo.escaped()}</b></td>")
                append("<td>Tanggal : ${DATE_FORMAT.format(sale.issuedAt)}</td>")
                append("<td>Petugas : ${sale.servedBy.escaped()}</td></tr></table>")

                val customer = sale.cart.customer
                append("<div style='border:1px solid #000;padding:1.5mm;margin:1.5mm 0'>")
                append("<b>Kepada Yth. : ${sale.customerName.escaped()}</b>")
                customer?.phone?.ifBlank { null }?.let { append(" &middot; Telp. ${it.escaped()}") }
                append("<br>Alamat : ${(customer?.defaultAddress ?: "—").escaped()}</div>")

                append("<table class=i><tr><th>No.</th><th>Nama Barang</th><th>Jumlah</th>")
                append("<th>Satuan</th><th style='width:24%'>Keterangan</th></tr>")
                sale.cart.lines.forEachIndexed { index, line ->
                    append("<tr><td class=c>${index + 1}</td><td><b>${line.printName}</b></td>")
                    append("<td class=c>${line.quantity.formatQuantity()}</td>")
                    append("<td class=c>${line.unitName.escaped()}</td><td></td></tr>")
                }
                append("</table><div style='font-size:13pt;margin:1.5mm 0'><b>")
                append(row("${sale.cart.lines.size} jenis barang", "TOTAL: ${sale.result.grandTotal.rupiah()}"))
                append("</b></div>")
                if (sale.result.isCredit) {
                    append("<table class=i><tr><td><b>STATUS: BELUM LUNAS (BON)</b></td>")
                    append("<td>Bayar (${sale.cart.paymentMethod.label}): ${sale.result.amountPaid.rupiah()}</td>")
                    append("<td><b>SISA PIUTANG: ${sale.result.outstandingAmount.rupiah()}</b></td></tr></table>")
                }
                append("<table class=c style='margin-top:2mm;page-break-inside:avoid'><tr>")
                listOf("Disiapkan" to "Gudang", "Dikirim" to "Sopir", "Diterima" to "Pelanggan")
                    .forEach { (action, role) ->
                        append("<td><b>$action,</b> ($role)<div style='height:14mm'></div>(________________)</td>")
                    }
                append("</tr></table>")
            },
        )

        private fun page(style: String, body: String) =
            "<!DOCTYPE html><html><head><meta charset=utf-8><style>" +
                "body{margin:0;font-family:sans-serif;color:#000}.c{text-align:center}" +
                ".r{display:flex;justify-content:space-between}hr{border:0;border-top:1px solid #000}" +
                "hr.d{border-top-style:dashed}$style</style></head><body>$body</body></html>"

        private fun row(left: String, right: String) = "<div class=r><span>$left</span><span>$right</span></div>"

        private fun BigDecimal.rupiah() = "Rp ${formatThousands()}"

        private val CartLine.printName: String
            get() = (product.name + (variant?.let { " — ${it.colorName}" } ?: "")).escaped()

        private fun String.escaped() = replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")
            .replace("\"", "&quot;").replace("'", "&#39;")
    }
}

val CompletedSale.customerName: String get() = cart.customer?.name ?: "Walk-in (Umum)"

/** Registered customer plus delivery means a Surat Jalan instead of a receipt. */
val CompletedSale.isDeliveryNote: Boolean get() = cart.customer != null && cart.isDeliveryRequired
