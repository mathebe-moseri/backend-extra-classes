using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using MimeKit;
using System;
using System.Data;
using System.Data.SqlClient;
using System.Threading.Tasks;

namespace extra_classes.Controllers
{
    [ApiController]
    public class extraClass : ControllerBase
    {
        private readonly IConfiguration _configuration;

        public extraClass(IConfiguration configuration)
        {
            _configuration = configuration;
        }

        // ---------------- GET endpoint to fetch all learners ----------------
        [HttpGet("get_learnerInfo")]
        public IActionResult get_learnerInfo([FromHeader(Name = "X-Admin-Key")] string? adminKey)
        {

            if (adminKey != _configuration["Admin:Key"])
                return Unauthorized();
            
            string query = @"SELECT Id, LearnerFirstName, LearnerSurname, Grade, Email, SchoolName,
                             ParentFullName, ParentCell, LearnerCell, CreatedAt, PaymentVerified,
                             ContractReceived, ReportCardReceived, AccessActivated
                             FROM ClassRegistrations";
            DataTable table = new DataTable();
            string SqlDataSource = _configuration.GetConnectionString("mathebe");

            using (SqlConnection myCon = new SqlConnection(SqlDataSource))
            {
                myCon.Open();
                using (SqlCommand myCommand = new SqlCommand(query, myCon))
                using (SqlDataReader myReader = myCommand.ExecuteReader())
                {
                    table.Load(myReader);
                }
            }
            return new JsonResult(table);
        }

        // ---------------- POST endpoint to add learner ----------------
        [HttpPost("add_learnerInfo")]
        public async Task<JsonResult> addLearnerInfo([FromBody] ClassRegistration learner)
        {
            if (learner == null)
                return new JsonResult(new { success = false, message = "Learner data is null" });

            // Registrations are closed until 1 January 2027
            if (_configuration["Registrations:Open"] != "true")
                return new JsonResult(new
                {
                    success = false,
                    closed = true,
                    message = "Registrations are closed for now and will open again on 1 January 2027."
                });

            string query = @"
                INSERT INTO ClassRegistrations
                (LearnerFirstName, LearnerSurname, Grade, Email, SchoolName, ParentFullName, ParentCell, LearnerCell)
                VALUES
                (@LearnerFirstName, @LearnerSurname, @Grade, @Email, @SchoolName, @ParentFullName, @ParentCell, @LearnerCell)";
            string SqlDataSource = _configuration.GetConnectionString("mathebe");

            using (SqlConnection conn = new SqlConnection(SqlDataSource))
            {
                conn.Open();
                using (SqlCommand cmd = new SqlCommand(query, conn))
                {
                    cmd.Parameters.AddWithValue("@LearnerFirstName", learner.LearnerFirstName ?? string.Empty);
                    cmd.Parameters.AddWithValue("@LearnerSurname", learner.LearnerSurname ?? string.Empty);
                    cmd.Parameters.AddWithValue("@Grade", learner.Grade ?? string.Empty);
                    cmd.Parameters.AddWithValue("@Email", learner.Email ?? string.Empty);
                    cmd.Parameters.AddWithValue("@SchoolName", learner.SchoolName ?? string.Empty);
                    cmd.Parameters.AddWithValue("@ParentFullName", learner.ParentFullName ?? string.Empty);
                    cmd.Parameters.AddWithValue("@ParentCell", learner.ParentCell ?? string.Empty);
                    cmd.Parameters.AddWithValue("@LearnerCell", learner.LearnerCell ?? string.Empty);
                    cmd.ExecuteNonQuery();
                }
            }

            // The learner is saved at this point. Now try the welcome email.
            bool emailSent = await SendWelcomeEmail(learner.Email, learner.LearnerFirstName);

            return new JsonResult(new
            {
                success = true,
                emailSent,
                message = emailSent
    ? "Thank you for registering! We've sent you an email with everything you need to know about testing the app."
    : "Registration received, but we could not send the confirmation email. Please contact us to complete your registration."
            });
        }

        // ---------------- POST endpoint to send contact emails ----------------
        [HttpPost("send_contact_email")]
        public async Task<JsonResult> SendContactEmail([FromBody] ContactMessage message)
        {
            if (message == null || string.IsNullOrWhiteSpace(message.Email) || string.IsNullOrWhiteSpace(message.Message))
                return new JsonResult(new { success = false, message = "Email or message cannot be empty." });

            bool sent = await SendContactToOwner(message.Email, message.Message);

            return new JsonResult(new
            {
                success = sent,
                message = sent
                    ? "Your message has been sent successfully! We'll get back to you shortly."
                    : "Sorry, your message could not be sent. Please try again later."
            });
        }

        // ---------------- POST endpoint for the WhatsApp contact notification ----------------
        [HttpPost("send_contact_whatsapp")]
        public async Task<JsonResult> SendWhatsappNotification([FromBody] WhatsappContact contact)
        {
            if (contact == null || string.IsNullOrWhiteSpace(contact.WhatsappNumber))
                return new JsonResult(new { success = false });

            string body =
                $"A user clicked SEND VIA WHATSAPP\n\n" +
                $"WhatsApp Number: {contact.WhatsappNumber}\n\n" +
                $"Message:\n{contact.Message}";

            // No reply-to here: the visitor gave a phone number, not an email address.
            bool sent = await SendEmail(OwnerAddress(), "New WhatsApp Contact", body);

            return new JsonResult(new { success = sent });
        }

        // ---------------- Email helpers (Gmail SMTP) ----------------
        private string OwnerAddress()
        {
            return _configuration["Gmail:Address"] ?? "mathebemoseri@gmail.com";
        }

        private async Task<bool> SendWelcomeEmail(string toEmail, string firstName)
        {
            string ownerEmail = OwnerAddress();



            string contractPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Documents", "learner_contract.pdf");

            string emailText = $"Dear {firstName},\n\n" +
                               $"Welcome to Ithute Remote! Thank you for registering.\n\n" +
                               $"You will be testing our app before it officially launches, take your time to explore it and get comfortable using it.\n\n" +
                               $"Once the app is launched, your first month will be free of charge, with full access to all our services.\n\n" +
                               $"Please note: this offer is only available to learners who complete all the lessons and quizzes in the app and share their feedback with us.\n\n" +
                               $"To get started, please wait a few hours. We will send you your login password so you can begin testing the app.\n\n" + $"If you have any questions, feel free to reply to this email or contact us at mathebemoseri@gmail.com.\n\n" +
                               $"Best regards,\n" +
                               $"The Ithute Remote Team";

            return await SendEmail(
                toEmail,
                "Welcome to Ithute Remote - You're Invited to Test Our App",
                emailText);
        }

        private async Task<bool> SendContactToOwner(string userEmail, string messageBody)
        {
            string body = $"From: {userEmail}\n\nMessage:\n{messageBody}";
            return await SendEmail(OwnerAddress(), "New Contact Form Message", body, userEmail);
        }

        private async Task<bool> SendEmail(string to, string subject, string body, string replyTo = null, string attachmentPath = null)
        {
            try
            {
                string fromAddress = OwnerAddress();
                string appPassword = _configuration["Gmail:AppPassword"];

                if (string.IsNullOrEmpty(appPassword))
                {
                    Console.WriteLine("Email error: Gmail:AppPassword is not configured.");
                    return false;
                }

                if (!MailboxAddress.TryParse(to, out var toMailbox))
                {
                    Console.WriteLine($"Email error: invalid recipient address '{to}'.");
                    return false;
                }

                var message = new MimeMessage();
                message.From.Add(new MailboxAddress("Ithute Remote", fromAddress));
                message.To.Add(toMailbox);
                message.Subject = subject;

                if (!string.IsNullOrWhiteSpace(replyTo) && MailboxAddress.TryParse(replyTo, out var replyToMailbox))
                    message.ReplyTo.Add(replyToMailbox);

                var builder = new BodyBuilder { TextBody = body };

                if (!string.IsNullOrEmpty(attachmentPath))
                {
                    if (System.IO.File.Exists(attachmentPath))
                        builder.Attachments.Add(attachmentPath);
                    else
                        Console.WriteLine($"Email warning: attachment not found at '{attachmentPath}'.");
                }

                message.Body = builder.ToMessageBody();

                using var smtp = new SmtpClient();
                await smtp.ConnectAsync("smtp.gmail.com", 587, SecureSocketOptions.StartTls);
                await smtp.AuthenticateAsync(fromAddress, appPassword);
                await smtp.SendAsync(message);
                await smtp.DisconnectAsync(true);

                Console.WriteLine($"Email sent to {to}: {subject}");
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Email error: {ex.Message}");
                return false;
            }
        }

        // ---------------- Models ----------------
        public class ClassRegistration
        {
            public string LearnerFirstName { get; set; }
            public string LearnerSurname { get; set; }
            public string Grade { get; set; }
            public string Email { get; set; }
            public string SchoolName { get; set; }
            public string ParentFullName { get; set; }
            public string ParentCell { get; set; }
            public string LearnerCell { get; set; }
        }

        public class ContactMessage
        {
            public string Email { get; set; }
            public string Message { get; set; }
        }

        public class WhatsappContact
        {
            public string WhatsappNumber { get; set; }
            public string Message { get; set; }
        }
    }
}