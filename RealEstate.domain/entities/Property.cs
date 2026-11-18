using System;
using System.Collections.Generic;
using System.Text;

namespace RealEstate.domain.entities
{
    public class Property
    {
        public int PropertyId { get; set; }

        public string PropertyCode { get; set; } = string.Empty;

        public string PropertyName { get; set; } = string.Empty;

        public string PropertyType { get; set; } = string.Empty;

        public string Address { get; set; } = string.Empty;

        public decimal Price { get; set; }

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}