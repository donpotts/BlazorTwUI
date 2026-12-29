#nullable enable
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using BlazorTwUI.Models;

namespace BlazorTwUI.Services;

public static partial class PdfEngineService
{
    // =========================================================================
    // TEMPLATE GENERATORS
    // =========================================================================
    public static PdfContractDocument CreateMasterServicesAgreement()
    {
        var doc = new PdfContractDocument
        {
            DocumentId = $"DOC-MSA-{DateTime.UtcNow.Year}-{Random.Shared.Next(1000, 9999)}",
            Title = "Master Services & Cloud Architecture Agreement",
            ContractType = "Enterprise Service Agreement & NDA",
            EffectiveDate = DateTime.UtcNow.Date,
            Status = "Pending Signatures"
        };

        doc.Pages.Add(new PdfContractPage
        {
            PageNumber = 1,
            Title = "Master Services Agreement (MSA)",
            Sections = new List<PdfContractSection>
            {
                new()
                {
                    Heading = "1. SCOPE AND RECITALS",
                    Paragraphs = new()
                    {
                        "This Master Services Agreement (\"Agreement\") is entered into effective as of the date indicated below by and between the Client Organization and Provider.",
                        "WHEREAS, Client desires to procure high-availability cloud architecture engineering, WebAssembly frontend development, and Zero-Trust cryptographic infrastructure services; and WHEREAS, Provider agrees to deliver such professional software engineering services."
                    }
                },
                new()
                {
                    Heading = "2. PROPRIETARY RIGHTS & WORK PRODUCT ASSIGNMENT",
                    Paragraphs = new()
                    {
                        "Provider hereby unconditionally assigns and transfers to Client all right, title, and interest in and to all deliverables, custom component libraries, architectures, and intellectual property developed exclusively pursuant to executed Statements of Work (SOW).",
                        "Neither party shall disclose, disseminate, or publish confidential trade secrets or cryptographic private keys without express written bilateral authorization."
                    }
                }
            }
        });

        doc.Pages.Add(new PdfContractPage
        {
            PageNumber = 2,
            Title = "Execution & Binding Attestations",
            Sections = new List<PdfContractSection>
            {
                new()
                {
                    Heading = "3. TERM, JURISDICTION & GOVERNING LAW",
                    Paragraphs = new()
                    {
                        "This Agreement shall remain in full force and effect for an initial term of twelve (12) months from the Effective Date and shall automatically renew for successive one-year periods unless terminated with thirty (30) days advance written notice.",
                        "This Agreement shall be governed by, construed, and enforced in accordance with the laws of the State of Delaware, without regard to conflicts of law principles."
                    }
                }
            }
        });

        // Fields
        doc.Fields.Add(new PdfContractField { Id = "fld-co", Page = 1, Type = PdfFieldType.Text, Label = "Client Enterprise Entity", Value = "Acme Global Industries LLC" });
        doc.Fields.Add(new PdfContractField { Id = "fld-init", Page = 1, Type = PdfFieldType.InitialHere, Label = "Page 1 Initials" });
        doc.Fields.Add(new PdfContractField { Id = "fld-sign", Page = 2, Type = PdfFieldType.SignHere, Label = "Authorized Officer Signature" });
        doc.Fields.Add(new PdfContractField { Id = "fld-date", Page = 2, Type = PdfFieldType.DateTimeStamp, Label = "Execution UTC Timestamp" });
        doc.Fields.Add(new PdfContractField { Id = "fld-ack", Page = 2, Type = PdfFieldType.Checkbox, Label = "Authority Acknowledgment", Placeholder = "I confirm executive signatory authority." });

        return doc;
    }

    public static PdfContractDocument CreateCommercialInvoice(string invoiceNumber, string clientName, decimal subtotal, decimal taxRate = 0.0825m)
    {
        decimal tax = Math.Round(subtotal * taxRate, 2);
        decimal total = subtotal + tax;

        var doc = new PdfContractDocument
        {
            DocumentId = invoiceNumber,
            Title = $"COMMERCIAL INVOICE — {invoiceNumber}",
            ContractType = "Commercial Invoice & Statement",
            EffectiveDate = DateTime.UtcNow.Date,
            Status = "Remittance Due"
        };

        doc.Pages.Add(new PdfContractPage
        {
            PageNumber = 1,
            Title = $"Commercial Invoice #{invoiceNumber}",
            Sections = new List<PdfContractSection>
            {
                new()
                {
                    Heading = "1. INVOICE PARTICULARS & BILL-TO ENTITY",
                    Paragraphs = new()
                    {
                        $"Bill To: {clientName} | Terms: Net 30 Days | Due Date: {DateTime.UtcNow.AddDays(30):yyyy-MM-dd}",
                        "Remit Payment to: Global Treasury Operations, 100 Financial Plaza, Suite 400. Wire Routing Transit: 121000358, Account: 9840192841."
                    }
                },
                new()
                {
                    Heading = "2. STATEMENT OF SERVICES & DELIVERABLES",
                    Paragraphs = new()
                    {
                        $"Professional Cloud Architecture Services: ${subtotal:N2}",
                        $"State and Municipal Sales/Excise Tax ({(taxRate * 100):F2}%): ${tax:N2}",
                        $"TOTAL REMITTANCE BALANCE DUE: ${total:N2} USD"
                    }
                }
            }
        });

        doc.Fields.Add(new PdfContractField { Id = "inv-name", Page = 1, Type = PdfFieldType.Text, Label = "Authorized Accounts Payable Approver", Value = "Jane M. Doe" });
        doc.Fields.Add(new PdfContractField { Id = "inv-sign", Page = 1, Type = PdfFieldType.SignHere, Label = "Remittance Approval Signature" });
        doc.Fields.Add(new PdfContractField { Id = "inv-date", Page = 1, Type = PdfFieldType.DateTimeStamp, Label = "Approval Date & Timestamp" });
        doc.Fields.Add(new PdfContractField { Id = "inv-ack", Page = 1, Type = PdfFieldType.Checkbox, Label = "Payment Authorization", Placeholder = "Approved for ACH electronic transfer.", Value = "true" });

        return doc;
    }

    public static PdfContractDocument CreateNonDisclosureAgreement(string disclosingParty, string receivingParty)
    {
        var doc = new PdfContractDocument
        {
            DocumentId = $"NDA-{DateTime.UtcNow.Year}-{Random.Shared.Next(1000, 9999)}",
            Title = "Mutual Non-Disclosure & Proprietary Information Agreement",
            ContractType = "Bilateral Non-Disclosure Agreement",
            EffectiveDate = DateTime.UtcNow.Date,
            Status = "Pending Mutual Signatures"
        };

        doc.Pages.Add(new PdfContractPage
        {
            PageNumber = 1,
            Title = "Mutual Confidentiality Agreement",
            Sections = new List<PdfContractSection>
            {
                new()
                {
                    Heading = "1. CONFIDENTIAL INFORMATION DEFINITION",
                    Paragraphs = new()
                    {
                        $"This Mutual Non-Disclosure Agreement is executed between {disclosingParty} (\"Disclosing Party\") and {receivingParty} (\"Receiving Party\").",
                        "Confidential Information shall comprise all non-public technical data, source code, neural models, architectural schemas, and business strategies disclosed directly or indirectly."
                    }
                },
                new()
                {
                    Heading = "2. NON-DISCLOSURE OBLIGATIONS & TERM",
                    Paragraphs = new()
                    {
                        "The Receiving Party agrees to protect the Confidential Information using the same degree of care, but not less than reasonable care, used to protect its own sensitive trade secrets.",
                        "Obligations under this Agreement shall endure for a term of three (3) years from the Effective Date."
                    }
                }
            }
        });

        doc.Fields.Add(new PdfContractField { Id = "nda-disc-sign", Page = 1, Type = PdfFieldType.SignHere, Label = $"{disclosingParty} Authorized Signature" });
        doc.Fields.Add(new PdfContractField { Id = "nda-recv-sign", Page = 1, Type = PdfFieldType.SignHere, Label = $"{receivingParty} Authorized Signature" });
        doc.Fields.Add(new PdfContractField { Id = "nda-date", Page = 1, Type = PdfFieldType.DateTimeStamp, Label = "Bilateral Execution Date" });

        return doc;
    }

    public static PdfContractDocument CreateCertificateOfCompletion(string recipientName, string courseOrProject, string issuer)
    {
        var doc = new PdfContractDocument
        {
            DocumentId = $"CERT-COMP-{DateTime.UtcNow.Year}-{Random.Shared.Next(1000, 9999)}",
            Title = "Certificate of Professional Mastery & Attestation",
            ContractType = "Professional Mastery Certificate",
            EffectiveDate = DateTime.UtcNow.Date,
            Status = "Certified"
        };

        doc.Pages.Add(new PdfContractPage
        {
            PageNumber = 1,
            Title = "Certificate of Professional Mastery",
            Sections = new List<PdfContractSection>
            {
                new()
                {
                    Heading = "AWARDED TO",
                    Paragraphs = new()
                    {
                        $"This certifies that {recipientName} has successfully demonstrated enterprise competence in {courseOrProject}.",
                        $"Conferred under authority of {issuer} following rigorous evaluation and verification of production-grade competencies."
                    }
                }
            }
        });

        doc.Fields.Add(new PdfContractField { Id = "cert-auth-sign", Page = 1, Type = PdfFieldType.SignHere, Label = "Certification Authority Signature", Value = issuer });
        doc.Fields.Add(new PdfContractField { Id = "cert-date", Page = 1, Type = PdfFieldType.DateTimeStamp, Label = "Conferral Date" });

        SealDocument(doc);
        FlattenDocument(doc);
        return doc;
    }

    /// <summary>
    /// Applies permanent cryptographic sealing and computes SHA-256 attestation digest.
    /// </summary>
    public static void SealDocument(PdfContractDocument doc, string? signerIp = null)
    {
        var payloadToHash = $"{doc.DocumentId}:{doc.Title}:{DateTime.UtcNow:O}:{doc.Fields.Count}:{doc.Pages.Count}";
        using var sha = SHA256.Create();
        var hashBytes = sha.ComputeHash(Encoding.UTF8.GetBytes(payloadToHash));
        doc.Sha256Fingerprint = Convert.ToHexString(hashBytes).ToLowerInvariant();

        doc.CertificateId = $"CERT-{DateTime.UtcNow.Year}-ESIGN-{Random.Shared.Next(10000, 99999)}";
        doc.SealedAtUtc = DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(signerIp)) doc.SignerIp = signerIp;
        doc.Status = "Executed & Sealed";
        doc.IsSealed = true;
        doc.IsReadOnly = true;
    }

}
